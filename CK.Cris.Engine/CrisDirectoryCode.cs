using CK.CodeGen;
using CK.Core;
using CK.Cris;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CK.Setup.Cris;

/// <summary>
/// The code of the <see cref="CrisDirectory"/> of an App (see <see cref="CrisDirectoryEngineAttributeImpl.Emit"/>): the
/// handler descriptors, the Cris members of the Poco classes and of their factories (the models), and the creation of
/// the directory with its models, provided to the services before anyone gets it.
/// </summary>
static class CrisDirectoryCode
{
    const string _configureServices = "void RealObjectConfigureServices( in StObjContextRoot.ServiceRegister register )";

    internal static bool Generate( IActivityMonitor monitor, INamespaceScope global, ITypeScope root, CrisTypeRegistry registry, PocoStubs stubs )
    {
        Throw.DebugAssert( registry.Sensitive != null );
        var sensitive = registry.Sensitive;
        var configure = root.FindFunction( _configureServices, analyzeHeader: true );
        if( configure == null )
        {
            monitor.Error( $"The legacy engine generated no '{_configureServices}': the CrisDirectory can't be provided." );
            return false;
        }
        global.FindOrCreateNamespace( "CK.Cris" )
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
        // The directory is created with its models by its private constructor.
        const string directory = "global::CK.Cris.CrisDirectory";
        const string models = "global::System.Collections.Generic.IReadOnlyList<global::CK.Cris.ICrisPocoModel>";
        root.Append( "[global::System.Runtime.CompilerServices.UnsafeAccessor( global::System.Runtime.CompilerServices.UnsafeAccessorKind.Constructor )]" ).NewLine()
            .Append( "static extern " ).Append( directory ).Append( " NewCrisDirectory( " ).Append( models ).Append( " models );" ).NewLine();
        var provide = root.CreateFunction( "void ProvideCrisDirectory( in StObjContextRoot.ServiceRegister register )" );
        provide.Append( "var models = new global::CK.Cris.ICrisPocoModel[]" ).NewLine()
               .Append( "{" ).NewLine();
        foreach( var e in registry.CrisTypes )
        {
            bool isCommand = e.Kind is CrisPocoKind.Command or CrisPocoKind.CommandWithResult;
            bool hasSensitiveData = sensitive.HasSensitiveData( e );
            var exposure = GetExposure( e );
            var classScope = global.FindOrCreateAutoImplementedClass( monitor, stubs.GetPocoFactoryClass( e.CrisPocoType ) );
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
            var p = global.FindOrCreateAutoImplementedClass( monitor, stubs.GetPocoClass( e.CrisPocoType ) );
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
            // The claimed property is implemented on the read-only Poco too (the Poco engine leaves it to us).
            var ro = p.FindType( "Immutable_CK" ) ?? p.CreateType( "internal sealed class Immutable_CK" );
            ro.Append( "CK.Cris.ICrisPocoModel CK.Cris.IImmutableCrisPoco.CrisPocoModel => _factory;" ).NewLine();
            if( isCommand )
            {
                ro.Append( "CK.Cris.ICrisCommandModel CK.Cris.IImmutableAbstractCommand.CrisPocoModel => _factory;" ).NewLine();
            }
            provide.Append( p.FullName ).Append( "._factory," ).NewLine();
        }
        provide.Append( "};" ).NewLine()
               .Append( "EndpointHelper.ProvideInstance( in register, typeof( " ).Append( directory ).Append( " ), NewCrisDirectory( models ) );" ).NewLine();
        configure.CreatePart( top: true ).Append( "ProvideCrisDirectory( in register );" ).NewLine();
        return true;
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
    internal static CrisExposure GetExposure( CrisType e ) => GetExposure( e.CrisPocoType );

    internal static CrisExposure GetExposure( IPrimaryPocoType p )
    {
        var exposure = CrisExposure.Public;
        // All the interfaces of the family: the primary, the secondary and the abstract ones.
        foreach( var t in p.SecondaryTypes.Select( s => s.Type ).Prepend( p.Type ).Concat( p.AllAbstractTypes.Select( a => a.Type ) ) )
        {
            if( t.IsDefined( typeof( PrivateAttribute ), false ) ) return CrisExposure.Private;
            if( t.IsDefined( typeof( InternalAttribute ), false ) ) exposure = CrisExposure.Internal;
        }
        return exposure;
    }
}
