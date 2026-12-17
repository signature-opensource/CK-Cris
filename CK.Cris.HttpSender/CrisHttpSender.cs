using CK.AppIdentity;
using CK.Core;
using CK.IO.Authentication;
using CK.Poco.Exc.Json;
using Polly;
using System;
using System.Buffers;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace CK.Cris.HttpSender;

/// <summary>
/// Supports sending Cris commands to "<see cref="IRemoteParty.Address"/>/.cris/net" endpoint, and the session commands
/// (<see cref="ICommandAuthenticationSession"/>) to the "<see cref="IRemoteParty.Address"/>/.cris/auth" endpoint.
/// The remote address must be a "http://" or "https://" address without any path or query part.
/// <para>
/// This sender is anonymous and can send any command that are in the "AllExchangeable" type set of the
/// receiver.
/// </para>
/// </summary>
public sealed partial class CrisHttpSender : ICrisHttpSender
{
    readonly HttpClient _httpClient;
    readonly TokenAndTimeoutHandler _topHandler;
    readonly IRemoteParty _remote;
    readonly Uri _endpointUrl;
    readonly Uri _authEndpointUrl;
    readonly PocoDirectory _pocoDirectory;
    readonly IPocoFactory<ICrisCallResult> _resultFactory;
    readonly TimeSpan _configuredTimeout;

    static readonly HttpRequestOptionsKey<TimeSpan> _timeoutKey = new HttpRequestOptionsKey<TimeSpan>( "Timeout" );

    static MCString? _protocolErrorMsg;
    static UserMessage ProtocolErrorMessage => new UserMessage( UserMessageLevel.Error,
                                                                _protocolErrorMsg ??= MCString.CreateNonTranslatable(
                                                                NormalizedCultureInfo.CodeDefault,
                                                                "Protocol error." ) );

    static MCString? _internalErrorMsg;
    private bool _skipAutomaticAuthorizationToken;

    static UserMessage InternalErrorMessage => new UserMessage( UserMessageLevel.Error,
                                                                _internalErrorMsg ??= MCString.CreateNonTranslatable(
                                                                NormalizedCultureInfo.CodeDefault,
                                                                "Internal error." ) );

    internal CrisHttpSender( IRemoteParty remote,
                             Uri endpointUrl,
                             bool disableServerCertificateValidation,
                             PocoDirectory pocoDirectory,
                             IPocoFactory<ICrisCallResult> resultFactory,
                             TimeSpan? timeout,
                             HttpRetryStrategyOptions? retryStrategy )
    {
        var httpHandler = new HttpClientHandler();
        if( disableServerCertificateValidation )
        {
            httpHandler.ServerCertificateCustomValidationCallback = ( message, cert, chain, errors ) => true;
        }
        HttpMessageHandler handler = httpHandler;
        if( retryStrategy != null )
        {
            var resilienceBuilder = new ResiliencePipelineBuilder<HttpResponseMessage>()
                                        .AddRetry( retryStrategy );
            handler = new ResilienceHandler( message => resilienceBuilder.Build() ) { InnerHandler = handler };
        }
        handler = _topHandler = new TokenAndTimeoutHandler { InnerHandler = handler };
        _httpClient = new HttpClient( handler );
        _configuredTimeout = timeout ?? TimeSpan.FromSeconds( 100 );
        _httpClient.Timeout = Timeout.InfiniteTimeSpan;
        _remote = remote;
        _endpointUrl = endpointUrl;
        // ".cris/auth" next to ".cris/net". This route answers in the format of the client applications: the full user
        // messages are required (the Json import reads only them). It reads the request with the filter that it names:
        // a client application names its own ("Client:{Name}"), a .NET sender is not one: it names "AllExchangeable".
        _authEndpointUrl = new Uri( endpointUrl, "auth?FullUserMessages&TypeFilterName=AllExchangeable" );
        _pocoDirectory = pocoDirectory;
        _resultFactory = resultFactory;
    }

    /// <inheritdoc />
    public IRemoteParty Remote => _remote;

    /// <inheritdoc />
    public bool SkipAutomaticAuthorizationToken
    {
        get => _skipAutomaticAuthorizationToken;
        set => _skipAutomaticAuthorizationToken = value;
    }

    /// <inheritdoc />
    public string? AuthorizationToken
    {
        get => _topHandler.Token;
        set => _topHandler.Token = value;
    }

    /// <inheritdoc />
    public Task<IExecutedCommand<T>> SendAsync<T>( IActivityMonitor monitor,
                                                   T command,
                                                   TimeSpan? timeout = null,
                                                   CancellationToken cancellationToken = default,
                                                   [CallerLineNumber] int lineNumber = 0,
                                                   [CallerFilePath] string? fileName = null )
        where T : class, IAbstractCommand
    {
        return DoSendAsync( monitor, command, throwError: false, lineNumber, fileName, timeout, cancellationToken );
    }

    /// <inheritdoc />
    public async Task<IExecutedCommand<T>> SendOrThrowAsync<T>( IActivityMonitor monitor,
                                                                T command,
                                                                TimeSpan? timeout = null,
                                                                CancellationToken cancellationToken = default,
                                                                [CallerLineNumber] int lineNumber = 0,
                                                                [CallerFilePath] string? fileName = null )
        where T : class, IAbstractCommand
    {
        var r = await DoSendAsync( monitor, command, throwError: true, lineNumber, fileName, timeout, cancellationToken ).ConfigureAwait( false );
        if( r.Result is ICrisResultError e )
        {
            throw e.CreateException( lineNumber, fileName );
        }
        return r;
    }

    /// <inheritdoc />
    public async Task<TResult> SendAndGetResultOrThrowAsync<TResult>( IActivityMonitor monitor,
                                                                      ICommand<TResult> command,
                                                                      TimeSpan? timeout = null,
                                                                      CancellationToken cancellationToken = default,
                                                                      [CallerLineNumber] int lineNumber = 0,
                                                                      [CallerFilePath] string? fileName = null )
    {
        var r = await SendOrThrowAsync( monitor, command, timeout, cancellationToken, lineNumber, fileName ).ConfigureAwait( false );
        return r.WithResult<TResult>().Result;
    }

    async Task<IExecutedCommand<T>> DoSendAsync<T>( IActivityMonitor monitor,
                                                    T command,
                                                    bool throwError,
                                                    int lineNumber,
                                                    string? fileName,
                                                    TimeSpan? timeout,
                                                    CancellationToken cancellationToken )
        where T : class, IAbstractCommand
    {
        byte[]? payloadResponse = null;
        try
        {
            using var payload = Util.RecyclableStreamManager.GetStream();
            _pocoDirectory.WriteJson( (IBufferWriter<byte>)payload, command, withType: true, PocoJsonExportOptions.Default );
            // The command is logged redacted: its [Sensitive] values (a login password) are never logged.
            // The interpolated string is evaluated only when the line is emitted.
            monitor.Info( CrisDirectory.CrisTag, $"Sending {command.ToLogString()} to '{_remote.FullName}'.", lineNumber, fileName );
            using var request = new HttpRequestMessage( HttpMethod.Post, command is ICommandAuthenticationSession ? _authEndpointUrl : _endpointUrl );

            payload.Position = 0;
            request.Content = new StreamContent( payload );
            // Required by "/.cris/auth" (like "/.cris", it refuses a non JSON POST).
            request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue( "application/json" );
            var ctx = ResilienceContextPool.Shared.Get( false, cancellationToken );
            try
            {
                if( !timeout.HasValue ) timeout = _configuredTimeout;
                // Normalizes TimeSpan.MaxValue to the less known System.Threading.Timeout.InfiniteTimeSpan
                // that is the one used by HttpClient.
                if( timeout.Value == TimeSpan.MaxValue ) timeout = Timeout.InfiniteTimeSpan;
                request.Options.Set( _timeoutKey, timeout.Value );

                ctx.Properties.Set( _contextKey, new CallContext( this, monitor ) );
                request.SetResilienceContext( ctx );

                using var response = await _httpClient.SendAsync( request, cancellationToken ).ConfigureAwait( false );
                response.EnsureSuccessStatusCode();
                payloadResponse = await response.Content.ReadAsByteArrayAsync( cancellationToken ).ConfigureAwait( false );
            }
            finally
            {
                ResilienceContextPool.Shared.Return( ctx );
            }

            ICrisCallResult? result = _resultFactory.ReadJson( payloadResponse, PocoJsonImportOptions.Default );
            if( result == null ) throw new Exception( "Received 'null' response." );
            if( !_skipAutomaticAuthorizationToken )
            {
                HandleAutomaticAuthorizationToken( monitor, command, result.Result );
            }
            return new ExecutedCommand<T>( command, result.Result, deferredExecutionInfo: null, events: null );
        }
        catch( Exception ex )
        {
            if( throwError ) throw;
            // The response body is never logged: it may contain a session token.
            var errorPayloadResponse = payloadResponse != null
                            ? $" (response of {payloadResponse.Length} bytes not logged)"
                            : null;
            monitor.Error( CrisDirectory.CrisTag, $"While sending: {command.ToLogString()}{errorPayloadResponse}", ex );
            var internalError = _pocoDirectory.Create<ICrisResultError>( e => e.Errors.Add( InternalErrorMessage ) );
            return new ExecutedCommand<T>( command, internalError, deferredExecutionInfo: null, events: null );
        }
    }

    // The session commands maintain the token: a session result with a token (a login, a refresh) sets it, the logout
    // and a failed refresh (the server has cleared the session) clear it. The session cookies (the binding secret that
    // a bearer token requires, the refresh secret) are kept by the HttpClientHandler.
    void HandleAutomaticAuthorizationToken( IActivityMonitor monitor, object command, object? result )
    {
        if( command is ILogoutSessionCommand )
        {
            _topHandler.Token = null;
            monitor.Info( $"Logout command: clearing AuthorizationToken." );
        }
        else if( result is ISessionResult session )
        {
            if( session.Success && session.Token != null )
            {
                _topHandler.Token = session.Token;
                monitor.Info( $"Updating the AuthorizationToken. Actor '{session.Info.UnsafeActualActor.ActorName} ({session.Info.UnsafeActualActor.ActorId})'." );
            }
            else if( command is IRefreshSessionCommand )
            {
                _topHandler.Token = null;
                monitor.Info( $"Refresh failed: clearing AuthorizationToken." );
            }
        }
    }


    /// <summary>
    /// Avoid exposing any Dispose() like method to the developper.
    /// </summary>
    internal void TearDown()
    {
        _httpClient.Dispose();
    }
}
