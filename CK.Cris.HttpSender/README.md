# Sending commands over HTTP

An application identity feature that turns a configured remote party into something you can send Cris
commands to. Configuration adds it; a resolved feature is the API.

## It is a feature on a remote, not a service you register.

[`CrisHttpSenderFeatureDriver`](CrisHttpSenderFeatureDriver.cs) walks every remote party at startup
and adds a [`CrisHttpSender`](CrisHttpSender.cs) to those that declare the optional `"CrisHttpSender"`
feature: the bare value `true` (the defaults) or its section. The section is its model,
[`CrisHttpSenderConfiguration`](CrisHttpSenderConfiguration.cs) (`Timeout`, `DisableServerCertificateValidation`), and
its `"Retry"` option (`CrisHttpSenderRetryOption`, its model `CrisHttpSenderRetryConfiguration`); any other key is an
error.

```jsonc
"Remotes": [
  {
    "PartyName": "$Backend",
    "Address": "https://backend.acme.com",
    "CrisHttpSender": {
      "Timeout": "00:00:30",
      "Retry": { "MaxRetryAttempts": 3, "BackoffType": "Exponential", "UseJitter": true }
    }
  }
]
```

The address is checked before anything is plugged, and the two refusals are errors that abort the
setup of that feature:

- it must parse as an absolute `http://` or `https://` URL;
- it must have **no path and no query** - `uri.PathAndQuery != "/"` is rejected.

The reason for the second is that the endpoint is derived, not configured: the sender always posts to
`<Address>/.cris/net`, and the session commands (the `ICommandAuthenticationSession` part of CK.IO.Authentication:
logins, refresh, logout...) to `<Address>/.cris/auth?FullUserMessages&TypeFilterName=AllExchangeable` (this route
answers in the format of the client applications: the query asks for the full user messages, the only ones the Json
import reads; a client application names its own filter there, the sender is not one: it names "AllExchangeable"). A
remote whose address already carries a path would silently produce a different endpoint, so it is refused instead.

Retry is opt-**in**: omit `"Retry"` (or set it to `false`) and a failed request is not retried; `"Retry": true` gives the
default retry strategy. A command is a POST that carries no idempotency key: a retried request whose first attempt
reached the server (a connection reset before the response, a 5xx after the handler ran) executes the command twice. Turn
it on only for a remote whose commands are idempotent. Omit `"Timeout"` and you get 100 seconds.

Getting the sender is then a feature lookup on the remote party, and sending is one call:

```csharp
var sender = remote.GetRequiredFeature<CrisHttpSender>();
var executed = await sender.SendAsync( monitor, command );
if( executed.Result is ICrisResultError error ) { /* error.Errors, error.LogKey */ }
```

`GetFeature<T>()` returns null when the remote doesn't declare `"CrisHttpSender"`;
`GetRequiredFeature<T>()` throws instead, which is what you want when the configuration is supposed to
guarantee it. Both come from `IParty`.

## Three send methods, and they differ only in how they fail.

```csharp
Task<IExecutedCommand<T>> SendAsync<T>( IActivityMonitor monitor, T command, TimeSpan? timeout = null, ... );
Task<IExecutedCommand<T>> SendOrThrowAsync<T>( IActivityMonitor monitor, T command, ... );
Task<TResult>             SendAndGetResultOrThrowAsync<TResult>( IActivityMonitor monitor, ICommand<TResult> command, ... );
```

`SendAsync` **never throws** - a transport failure, a malformed response and a remote validation error
all arrive as an `ICrisResultError` in `IExecutedCommand.Result`, and the caller tests for it.
`SendOrThrowAsync` does the same call and converts that error into an exception via
`ICrisResultError.CreateException`. `SendAndGetResultOrThrowAsync` goes one step further and unwraps
the result value.

The sender logs the command it sends (an Info line) and, on error, the command again: the command is logged redacted
(`ToLogString()`: its `[Sensitive]` values, like a login password, are `"[Redacted]"`), and the response body is never
logged (it may hold a session token), only its length.

The `[CallerLineNumber]` and `[CallerFilePath]` parameters on all three reach the log line the sender
writes before sending. On the two throwing overloads they go further: they are passed to
`ICrisResultError.CreateException`, so the exception points at the call site rather than at the
sender. On `SendAsync`, which never throws, they are only log decoration.

The one error message the sender produces itself is `"Internal error."`, deliberately
non-translatable and deliberately vague: what actually happened is in the log, not in the user-facing
message.

## The timeout is not the `HttpClient` timeout.

```csharp
_configuredTimeout = timeout ?? TimeSpan.FromSeconds( 100 );
_httpClient.Timeout = Timeout.InfiniteTimeSpan;
```

The client's own timeout is switched off and the deadline is carried per request, in an
`HttpRequestOptionsKey<TimeSpan>` read by
[`TokenAndTimeoutHandler`](CrisHttpSender.TokenAndTimeoutHandler.cs). That is what makes the
`timeout` parameter on each send method work at all - `HttpClient.Timeout` is per client, and it
would also cut the retry sequence short rather than each attempt.

The handler stack is built bottom-up in the constructor: `HttpClientHandler`, then optionally a Polly
`ResilienceHandler` carrying the retry strategy, then `TokenAndTimeoutHandler` on top. Being
outermost has two consequences. The deadline is a linked `CancellationTokenSource` covering the
**whole** retry sequence, not each attempt - three retries do not get three timeouts. And the bearer
header is stamped once, before the first attempt, so changing `AuthorizationToken` mid-flight does not
affect a request already retrying.

That handler also distinguishes the two ways a request stops: an `OperationCanceledException` raised
while the caller's own token is *not* cancelled is the deadline, and it is rethrown as a
`TimeoutException`.

`DisableServerCertificateValidation` accepts every certificate. It is one boolean, read from inside
the `"CrisHttpSender"` section rather than from the remote's root, and it is what it says.

## The authorization token maintains itself.

```csharp
public bool SkipAutomaticAuthorizationToken { get; set; }   // defaults to false
public string? AuthorizationToken { get; set; }
```

By default the sender watches the session commands going through it and updates the bearer token from their
results: the token of a successful `ISessionResult` (a login of any scheme, a refresh) is set, an
`ILogoutSessionCommand` or a failed `IRefreshSessionCommand` (the server has cleared the session) clears it. Log in
once and subsequent commands are authenticated with no further work.

A bearer token is accepted by the server only with the binding secret of its session: it is a cookie that the server
sets with the session (with the refresh secret, for `/.cris/auth`). The sender's `HttpClientHandler` keeps the cookies
of the remote, so this is transparent; a token set by hand without its session's cookies is anonymous.

Setting the token by hand is supported, and the property doc says what to do first: set
`SkipAutomaticAuthorizationToken` to true, or the next login result overwrites it.

The sender is described as *anonymous*, and the sentence that matters is the one about what it may
send: *"can send any command that are in the 'AllExchangeable' type set of the receiver"* - the
remote's Poco type set is the boundary, not anything declared here.

Every retry is logged as a warning under the `Cris` tag, naming the remote and the attempt number - so
a slow call that eventually succeeds leaves a trace rather than disappearing. The status code is in
there only when the attempt produced a response; an attempt that threw logs the exception instead.

## Requires.

- `CK.AppIdentity`, for `IRemoteParty`, `ApplicationIdentityFeatureDriver` and the feature lifetime.
- `CK.IO.Authentication`, for the session commands and results the sender recognizes.
- `CK.Poco.Exc.Json`, for reading and writing the commands and results on the wire.
- `Polly.Core`, for the retry pipeline.
