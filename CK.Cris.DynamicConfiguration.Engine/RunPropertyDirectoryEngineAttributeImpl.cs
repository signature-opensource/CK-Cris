using CK.CodeGen;
using CK.Core;
using CK.Cris.DynamicConfiguration;
using CK.Engine.ReaDI;
using CK.TypeCache;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CK.Setup;

/// <summary>
/// The engine of <see cref="RunPropertyDirectory"/> (through its <see cref="RunPropertyDirectoryEngineAttribute"/>): in
/// every App that contains it, emits the code that creates the directory with the run properties of the App and
/// provides it to the registration of the services, before anyone gets it.
/// <para>
/// The run properties are the <see cref="RunAttribute"/> values of the configurable singletons and of the configurable
/// real objects of the App (<see cref="AppGenContext.TryGetConfigurableTypes"/>, <see cref="ConfigurationRunValue.TryCollect"/>):
/// their path is the name of the configurable type, then the path of the value in its model
/// (<c>"CrisExecutionHost:ParallelRunnerCount"</c>). Their accessors are typed, from the root services (no reflection at
/// run time). The ones that the configuration of the App restricts below Run (<see cref="BinPathConfiguration.LockedRunValues"/>,
/// written by the App builder from the <c>"$LOCK"</c>) are generated as not changeable.
/// </para>
/// </summary>
[ReaDI]
public sealed class RunPropertyDirectoryEngineAttributeImpl : EngineAttributeImpl<ICachedType, RunPropertyDirectoryEngineAttribute>
{
    const string _configureServices = "void RealObjectConfigureServices( in StObjContextRoot.ServiceRegister register )";

    /// <summary>
    /// Emits the creation of the <see cref="RunPropertyDirectory"/> of the App (the legacy engine generates the root type
    /// and the registration of the auto services, that takes the provided instance).
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="app">The App.</param>
    /// <param name="legacy">The code that the legacy engine generated for the App.</param>
    [ReaDI]
    public void Emit( IActivityMonitor monitor, AppGenContext app, LegacyAppCode legacy )
    {
        if( app.IsUnifiedPure ) return;
        if( !app.TryGetConfigurableTypes( monitor, out var all ) ) return;
        var configure = legacy.RootType.FindFunction( _configureServices, analyzeHeader: true );
        if( configure == null )
        {
            monitor.Error( $"The legacy engine generated no '{_configureServices}' for the {app}: its run properties can't be provided." );
            return;
        }
        var locked = app.Group.Configurations[0].LockedRunValues;
        var properties = new List<(string Path, Type Owner, ConfigurationRunValue Value)>();
        bool success = true;
        foreach( var c in all )
        {
            if( !ConfigurationModelDescription.TryGet( c.Type, out var description, out var error )
                || !ConfigurationRunValue.TryCollect( description, out var values, out error ) )
            {
                monitor.Error( $"Invalid run values of the {c}. {error}" );
                success = false;
                continue;
            }
            properties.AddRange( values.Select( v => ($"{c.Name}:{v.Path}", c.Type, v) ) );
        }
        if( !success ) return;
        properties.Sort( ( a, b ) => StringComparer.OrdinalIgnoreCase.Compare( a.Path, b.Path ) );

        const string directory = "global::CK.Cris.DynamicConfiguration.RunPropertyDirectory";
        const string runProperty = "global::CK.Cris.DynamicConfiguration.RunProperty";
        var root = legacy.RootType;
        // The directory is created with its properties by its private constructor.
        root.Append( "[global::System.Runtime.CompilerServices.UnsafeAccessor( global::System.Runtime.CompilerServices.UnsafeAccessorKind.Constructor )]" ).NewLine()
            .Append( "static extern " ).Append( directory ).Append( " NewRunPropertyDirectory( " ).Append( runProperty ).Append( "[] properties );" ).NewLine();
        var provide = root.CreateFunction( "void ProvideRunPropertyDirectory( in StObjContextRoot.ServiceRegister register )" );
        provide.Append( "var properties = new " ).Append( runProperty ).Append( "[] {" ).NewLine();
        foreach( var (path, ownerType, v) in properties )
        {
            // The owner is a singleton of the App (a configurable singleton or a real object): its values are reached
            // through its instance.
            var owner = $"(({ownerType.ToGlobalTypeName()})s.GetService( typeof( {ownerType.ToGlobalTypeName()} ) )!)";
            var access = owner + string.Concat( v.Names.Select( n => "." + n ) );
            var valueType = v.ValueType.ToGlobalTypeName();
            provide.Append( "    new " ).Append( runProperty ).Append( "( " ).AppendSourceString( path )
                   .Append( ", typeof( " ).Append( valueType ).Append( " ), " )
                   .Append( locked.Contains( path ) ? "false" : "true" ).Append( "," ).NewLine()
                   .Append( "        s => " ).Append( access ).Append( "," ).NewLine()
                   .Append( "        ( s, v ) => " ).Append( access ).Append( " = (" ).Append( valueType ).Append( ")v! )," ).NewLine();
        }
        provide.Append( "};" ).NewLine()
               .Append( "EndpointHelper.ProvideInstance( in register, typeof( " ).Append( directory ).Append( " ), NewRunPropertyDirectory( properties ) );" ).NewLine();
        configure.CreatePart( top: true ).Append( "ProvideRunPropertyDirectory( in register );" ).NewLine();
        if( properties.Count > 0 )
        {
            monitor.Info( $"{properties.Count} run propert{(properties.Count > 1 ? "ies" : "y")}: '{properties.Select( p => locked.Contains( p.Path ) ? p.Path + " (restricted)" : p.Path ).Concatenate( "', '" )}'." );
        }
    }
}
