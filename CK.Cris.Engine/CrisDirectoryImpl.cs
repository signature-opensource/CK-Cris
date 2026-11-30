using CK.CodeGen;
using CK.Core;
using CK.Cris;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace CK.Setup.Cris;

/// <summary>
/// Code generator of the <see cref="CrisDirectory"/> service.
/// </summary>
public partial class CrisDirectoryImpl : CSCodeGeneratorType, IAttributeContextBoundInitializer
{
    // Auto registers IAmbientValues, ICrisResultError so that tests don't have to register them explicitly: registering CrisDirectory is enough.
    void IAttributeContextBoundInitializer.Initialize( IActivityMonitor monitor, ITypeAttributesCache owner, MemberInfo m, Action<Type> alsoRegister )
    {
        alsoRegister( typeof( ICrisPocoPart ) );
        alsoRegister( typeof( CK.Cris.AmbientValues.IAmbientValues ) );
        alsoRegister( typeof( ICrisResultError ) );
    }

    /// <inheritdoc />
    public override CSCodeGenerationResult Implement( IActivityMonitor monitor, Type classType, ICSCodeGenerationContext c, ITypeScope scope )
    {
        // Skips the purely unified BinPath.
        if( c.CurrentRun.ConfigurationGroup.IsUnifiedPure ) return CSCodeGenerationResult.Success;
        // Waits for the IPocoTypeSystem.
        return new CSCodeGenerationResult( nameof( WaitForPocoTypeSystem ) );
    }

    CSCodeGenerationResult WaitForPocoTypeSystem( IActivityMonitor monitor, ICSCodeGenerationContext c, [WaitFor] IPocoTypeSystem typeSystem )
    {
        using( monitor.OpenInfo( $"IPocoTypeSystem is available: discovering Cris Poco types." ) )
        {
            var registry = CrisTypeRegistry.Create( monitor, typeSystem, c.CurrentRun.EngineMap );
            if( registry == null ) return CSCodeGenerationResult.Failed;

            // Expose the internal CrisTypeRegistry type. Attribute handlers use it to register the handlers.
            c.CurrentRun.ServiceContainer.Add( registry );
            // One more step to let the attributes register their handlers.
            // Once done, the public ICrisDirectoryServiceEngine will be published.
            return new CSCodeGenerationResult( nameof( DoImplement ) );
        }
    }


    CSCodeGenerationResult DoImplement( IActivityMonitor monitor, Type classType, ICSCodeGenerationContext c, ITypeScope scope, CrisTypeRegistry registry )
    {
        Throw.CheckState( "Applies only to the CrisDirectory class.", classType == typeof( CrisDirectory ) );

        if( !CheckICommandHandlerMissingImplementations( monitor, registry ) )
        {
            return CSCodeGenerationResult.Failed;
        }

        scope.Workspace.Global.FindOrCreateNamespace( "CK.Cris" )
                               .CreateType( "sealed class CrisHandlerDescriptor : CK.Cris.ICrisPocoModel.IHandler" )
                               .Append( """
                                        public CrisHandlerDescriptor( IStObjFinalClass type,
                                                                      string methodName,
                                                                      Type[] parameters,
                                                                      CK.Cris.CrisHandlerKind kind,
                                                                      string fileName,
                                                                      int lineNumber,
                                                                      ulong optionalParameters )
                                        {
                                            _optionalParameters = optionalParameters;
                                            Type = type;
                                            MethodName = methodName;
                                            Parameters = parameters;
                                            Kind = kind;
                                            FileName = fileName;
                                            LineNumber = lineNumber;
                                        }

                                        public IStObjFinalClass Type { get; }

                                        public string MethodName { get; }

                                        public CK.Cris.CrisHandlerKind Kind { get; }

                                        public IReadOnlyList<Type> Parameters { get; }

                                        // Bit i is set when the parameter i has a default value.
                                        readonly ulong _optionalParameters;

                                        public bool IsOptionalParameter( int index ) => index >= 0 && index < 64 && (_optionalParameters & (1UL << index)) != 0;

                                        public string FileName { get; }

                                        public int LineNumber { get; }
                                        """ );
        using var scopeRegion = scope.Region();

        scope.Append( "public " ).Append( scope.Name ).Append( "() : base( CreateCommands() ) {}" ).NewLine();

        scope.Append( "static IReadOnlyList<CK.Cris.ICrisPocoModel> CreateCommands()" )
             .OpenBlock()
             .Append( "var list = new CK.Cris.ICrisPocoModel[]" ).NewLine()
             .Append( "{" ).NewLine();
        // Before using the CrisTypes and exposing the ICrisDirectoryServiceEngine:
        //  - Analyze the AmbientServiceValues.
        //  - sets, for each of them, the handler lists to an empty list if they are null (or useless because the CrisType is not handled).
        if( !registry.SettleAmbientValues( monitor ) )
        {
            return CSCodeGenerationResult.Failed;
        }
        var sensitive = CrisSensitiveData.Create( monitor, registry.CrisTypes );
        if( sensitive == null )
        {
            return CSCodeGenerationResult.Failed;
        }
        bool success = true;
        foreach( var e in registry.CrisTypes )
        {
            bool isCommand = e.Kind is CrisPocoKind.Command or CrisPocoKind.CommandWithResult;
            e.CloseRegistration( monitor );
            registry.CheckSafeAmbientValues( monitor, e );
            // An endpoint only command is executed inline by its receiving endpoint: it cannot need a
            // configured background context.
            if( e.IsHandled
                && typeof( ICommandEndpointOnly ).IsAssignableFrom( e.CrisPocoType.Type )
                && e.AmbientServicesConfigurators.Count > 0 )
            {
                monitor.Error( $"Command '{e.PocoName}' is an ICommandEndpointOnly: it cannot have [ConfigureAmbientServices] handlers " +
                               $"(found: {e.AmbientServicesConfigurators.Select( h => $"{h.Owner.ClassType:N}.{h.Method.Name}" ).Concatenate()})." );
                success = false;
            }
            bool hasSensitiveData = sensitive.HasSensitiveData( e );
            var exposure = GetExposure( e );
            if( exposure != CrisExposure.Public )
            {
                if( !isCommand )
                {
                    monitor.Error( $"'{e.PocoName}' is an event: [Internal] and [Private] apply to commands only." );
                    success = false;
                }
                else if( exposure == CrisExposure.Private && !e.IsHandled )
                {
                    monitor.Warn( $"Command '{e.PocoName}' is [Private] and has no command handler: it cannot be executed in this application." );
                }
            }
            var classScope = scope.Namespace.FindOrCreateAutoImplementedClass( monitor, c.Assembly.GetPocoStubs().GetPocoFactoryClass( e.CrisPocoType ) );
            using( classScope.Region() )
            {
                classScope.Definition.BaseTypes.Add( new ExtendedTypeName( isCommand ? "CK.Cris.ICrisCommandModel" : "CK.Cris.ICrisPocoModel" ) );
                classScope.Append( "public Type CommandType => PocoClassType;" ).NewLine()
                 .Append( "public int CrisPocoIndex => " ).Append( e.CrisPocoIndex ).Append( ";" ).NewLine()
                 .Append( "public string PocoName => Name;" ).NewLine()
                 .Append( "public CK.Cris.CrisPocoKind Kind => " ).Append( e.Kind ).Append( ";" ).NewLine()
                 .Append( "public Type ResultType => " ).AppendTypeOf( e.CommandResultType?.Type ?? typeof( void ) ).Append( ";" ).NewLine()
                 .Append( "CK.Cris.ICrisPoco CK.Cris.ICrisPocoModel.Create() => (CK.Cris.ICrisPoco)Create();" ).NewLine()
                 .Append( "public bool IsHandled => " ).Append( e.IsHandled ).Append( ";" ).NewLine()
                 .Append( "public bool EndpointMustConfigureServices => " ).Append( e.AmbientServicesConfigurators.Count > 0 ).Append( ";" ).NewLine()
                 .Append( "public bool BackgroundMustRestoreServices => " ).Append( e.AmbientServicesRestorers.Count > 0 ).Append( ";" ).NewLine()
                 .Append( "public bool HasSensitiveData => " ).Append( hasSensitiveData ).Append( ";" ).NewLine()
                 .Append( "public CK.Cris.CrisExposure Exposure => CK.Cris.CrisExposure." ).Append( exposure.ToString() ).Append( ";" ).NewLine();
                sensitive.GenerateTransformSensitiveStrings( e, classScope );

                // ImmutableArray<string> AmbientValuePropertyNames
                if( e.AmbientValueFields.Count > 0 )
                {
                    classScope.Append( "static readonly ImmutableArray<string> _ambientValues = ImmutableArray.Create( " )
                     .AppendArray( e.AmbientValueFields.Select( f => f.Name ) ).Append( " );" ).NewLine()
                     .Append( "public ImmutableArray<string> AmbientValuePropertyNames => _ambientValues;" ).NewLine();
                }
                else
                {
                    classScope.Append( "public ImmutableArray<string> AmbientValuePropertyNames => ImmutableArray<string>.Empty;" ).NewLine();
                }

                // ImmutableArray<CK.Cris.ICrisPocoModel.IHandler> Handlers
                // Follow the logical order of the handlers.
                IEnumerable<HandlerBase> allHandlers = ((IEnumerable<HandlerBase>)e.IncomingValidators)
                                                        .Concat( e.HandlingValidators );
                if( e.CommandHandler != null ) allHandlers = allHandlers.Append( e.CommandHandler );
                allHandlers = allHandlers.Concat( e.PostHandlers )
                                         .Concat( e.EventHandlers )!;

                if( allHandlers.Any() )
                {
                    classScope.Append( "static readonly ImmutableArray<CK.Cris.ICrisPocoModel.IHandler> _handlers = ImmutableArray.Create( new CK.Cris.ICrisPocoModel.IHandler[] {" ).NewLine();
                    foreach( var handler in allHandlers )
                    {
                        classScope.Append( "new CK.Cris.CrisHandlerDescriptor(" ).NewLine()
                         .Append( "CK.StObj.GeneratedRootContext.ToLeaf( " ).AppendTypeOf( handler.Owner.ClassType ).Append( " )," ).NewLine()
                         .AppendSourceString( handler.Method.Name ).Append( "," ).NewLine()
                         .AppendArray( handler.Parameters.Select( p => p.ParameterType ) ).Append( "," )
                         .Append( handler.Kind ).Append( "," )
                         .AppendSourceString( handler.FileName ).Append( "," )
                         .Append( handler.LineNumber ).Append( "," )
                         .Append( OptionalParametersMask( handler ) ).Append( "UL" )
                         .Append( ")," ).NewLine();
                    }
                    classScope.Append( "} );" ).NewLine()
                     .Append( "public ImmutableArray<CK.Cris.ICrisPocoModel.IHandler> Handlers => _handlers;" );
                }
                else
                {
                    classScope.Append( "public ImmutableArray<CK.Cris.ICrisPocoModel.IHandler> Handlers => ImmutableArray<CK.Cris.ICrisPocoModel.IHandler>.Empty;" );
                }
                classScope.NewLine();

                if( isCommand )
                {
                    classScope.Append( "public CK.Cris.ExecutedCommand CreateExecutedCommand( CK.Cris.IAbstractCommand command, object? r, ImmutableArray<UserMessage> v, ImmutableArray<CK.Cris.IEvent> e, CK.Cris.IDeferredCommandExecutionContext d )" )
                        .OpenBlock()
                        .Append( "Throw.CheckArgument( command?.CrisPocoModel == this );" ).NewLine()
                        .Append( "return new CK.Cris.ExecutedCommand<" ).Append( e.CrisPocoType.ImplTypeName ).Append( ">( (" ).Append( e.CrisPocoType.ImplTypeName ).Append( ")command, r, v, e, d );" )
                        .CloseBlock();
                }
            }

            // The CrisPocoModel is the _factory field.
            var p = scope.Namespace.FindOrCreateAutoImplementedClass( monitor, c.Assembly.GetPocoStubs().GetPocoClass( e.CrisPocoType ) );
            p.GeneratedByComment().NewLine();
            if( isCommand )
            {
                p.Append( "CK.Cris.ICrisPocoModel CK.Cris.ICrisPoco.CrisPocoModel => _factory;" ).NewLine()
                 .Append( "public CK.Cris.ICrisCommandModel CrisPocoModel => _factory;" ).NewLine();
            }
            else
            {
                p.Append( "public CK.Cris.ICrisPocoModel CrisPocoModel => _factory;" ).NewLine();
            }
            scope.Append( p.FullName ).Append( "._factory," ).NewLine();
        }
        if( !success )
        {
            return CSCodeGenerationResult.Failed;
        }
        scope.Append( "};" ).NewLine()
             .Append( "return list;" )
             .CloseBlock();

        // Expose the public ICrisDirectoryServiceEngine.
        c.CurrentRun.ServiceContainer.Add<ICrisDirectoryServiceEngine>( registry );

        return CSCodeGenerationResult.Success;
    }

    // Bit i is set when the parameter i has a default value (an optional service, see VariableCachedServices). Computed
    // here, at setup: the runtime handler model (ICrisPocoModel.IHandler.IsOptionalParameter) needs no reflection.
    static ulong OptionalParametersMask( HandlerBase handler )
    {
        ulong mask = 0;
        foreach( var p in handler.Parameters )
        {
            if( p.HasDefaultValue && p.Position < 64 ) mask |= 1UL << p.Position;
        }
        return mask;
    }

    // The most restrictive exposure declared by the interfaces of the family or by its parts (computed here, at setup:
    // the runtime never uses reflection for it).
    static CrisExposure GetExposure( CrisType e )
    {
        var p = e.CrisPocoType;
        var exposure = CrisExposure.Public;
        // All the interfaces of the family: the primary, the secondary and the abstract ones.
        foreach( var t in p.SecondaryTypes.Select( s => s.Type ).Prepend( p.Type ).Concat( p.AllAbstractTypes.Select( a => a.Type ) ) )
        {
            if( t.IsDefined( typeof( PrivateAttribute ), false ) ) return CrisExposure.Private;
            if( t.IsDefined( typeof( InternalAttribute ), false ) ) exposure = CrisExposure.Internal;
        }
        return exposure;
    }

    static bool CheckICommandHandlerMissingImplementations( IActivityMonitor monitor, CrisTypeRegistry registry )
    {
        var success = true;
        var missingHandlers = registry.CrisTypes.Where( c => c.CommandHandler == null );
        foreach( var c in missingHandlers )
        {
            if( c.ExpectedHandlerService != null )
            {
                if( c.CrisPocoType.ClosureInterface != null )
                {
                    monitor.Error( $"Service '{c.ExpectedHandlerService.ClassType:N}' must implement a command handler method for closed command {c.PocoName} of the closing type {c.CrisPocoType.ClosureInterface:N}." );
                }
                else
                {
                    monitor.Error( $"Service '{c.ExpectedHandlerService.ClassType:N}' must implement a command handler method for unclosed command {c.PocoName} of primary type {c.CrisPocoType.Type:N}." );
                }
                success = false;
            }
        }
        return success;
    }
}
