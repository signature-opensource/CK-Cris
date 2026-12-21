using CK.Core;
using CK.Cris;
using CK.Engine.ReaDI;
using CK.TypeCache;
using System.Linq;

namespace CK.Setup.Cris;

/// <summary>
/// The engine of <see cref="CrisDirectory"/> (through its <see cref="CrisDirectoryEngineAttribute"/>), in every App that
/// contains it:
/// <list type="number">
///     <item>discovers the commands and the events in the Poco type system: the <see cref="CrisTypeRegistry"/>;</item>
///     <item>the engine attributes of the handler methods and of the ambient values register in it;</item>
///     <item>closes it: settles the ambient values and checks the handlers; the result is the <see cref="ICrisDirectoryServiceEngine"/>;</item>
///     <item>gives it to the legacy code generators (<see cref="LegacyServices"/>): the executor, the receiver;</item>
///     <item>once the legacy code is generated, emits the directory (<see cref="CrisDirectoryCode"/>);</item>
///     <item>compiles the frontiers of the App with its types (<see cref="CrisFrontierCompiler"/>), the named ones are the
///     <c>"Frontiers"</c> of the "Cris" configurable singleton (<see cref="CrisConfiguration"/>);</item>
///     <item>describes the commands and the events (<see cref="CrisDescription"/>): the section "Cris" of the <see cref="AppDescription"/>.</item>
/// </list>
/// </summary>
[ReaDI]
sealed class CrisDirectoryEngineAttributeImpl : EngineAttributeImpl<ICachedType, CrisDirectoryEngineAttribute>
{
    /// <summary>
    /// Discovers the commands and the events of the App. The purely unified App never has one: it holds the IPoco and
    /// the real objects only (the handlers of its real objects register nothing, see <see cref="BaseHandlerAttributeImpl{TAttr}"/>).
    /// </summary>
    [ReaDI]
    public CrisTypeRegistry? CreateRegistry( IActivityMonitor monitor, AppGenContext app, IPocoTypeSystem typeSystem, LegacyEngineMap map )
    {
        using( monitor.OpenInfo( "Discovering Cris Poco types." ) )
        {
            return CrisTypeRegistry.Create( monitor, typeSystem, map.EngineMap );
        }
    }

    /// <summary>
    /// Closes the registry once every handler has registered: settles the ambient values and checks the handlers.
    /// </summary>
    [ReaDI]
    public ICrisDirectoryServiceEngine? Close( IActivityMonitor monitor, AppGenContext app, Closed<CrisTypeRegistry> closed )
    {
        var registry = closed.Value;
        return registry.Close( monitor ) ? registry : null;
    }

    /// <summary>
    /// The legacy code generators (the directory, the executor, the receiver, AspNet, TypeScript) take the directory
    /// from their services.
    /// </summary>
    [ReaDI]
    public void Publish( AppGenContext app, ICrisDirectoryServiceEngine directory, LegacyServices services ) => services.Add( directory );

    /// <summary>
    /// Emits the directory of the App: the descriptors of the handlers, the Cris members of the Poco classes, and the
    /// creation of the <see cref="CrisDirectory"/> with its models (the legacy engine generates the Poco classes, the
    /// root type and the registration of the services, that takes the provided instance).
    /// </summary>
    [ReaDI]
    public void Emit( IActivityMonitor monitor, AppGenContext app, ICrisDirectoryServiceEngine directory, LegacyEngineMap map, LegacyAppCode legacy )
    {
        CrisDirectoryCode.Generate( monitor, app.Code.Global, legacy.RootType, (CrisTypeRegistry)directory, map.PocoStubs );
    }

    /// <summary>
    /// The compiler of the frontiers of the App: the channels compile their frontiers with it. The named frontiers are the
    /// <c>"Frontiers"</c> of the "Cris" configurable singleton (none when the App doesn't hold it).
    /// </summary>
    [ReaDI]
    public CrisFrontierCompiler? CreateFrontierCompiler( IActivityMonitor monitor, AppGenContext app, IPocoTypeSystem typeSystem, ICrisDirectoryServiceEngine directory )
    {
        if( !app.TryReadConfiguration<CrisConfiguration>( monitor, out var configuration ) ) return null;
        var frontiers = CrisFrontiers.TryRead( monitor, CrisAppBuilderContributor.FrontiersPath, configuration?.Frontiers );
        return frontiers != null ? new CrisFrontierCompiler( typeSystem, (CrisTypeRegistry)directory, frontiers ) : null;
    }

    /// <summary>
    /// The description of the commands and the events of the App: the contributors complete it (the routes of
    /// CK.Cris.AspNet.Engine).
    /// </summary>
    [ReaDI]
    public CrisDescription CreateDescription( AppGenContext app, ICrisDirectoryServiceEngine directory ) => new CrisDescription( (CrisTypeRegistry)directory );

    /// <summary>
    /// Adds the section "Cris" to the description of the App, once every contributor of the <see cref="CrisDescription"/>
    /// is done.
    /// </summary>
    [ReaDI]
    public void Describe( IActivityMonitor monitor, AppGenContext app, Closed<CrisDescription> cris, AppDescription description )
    {
        description.Add( monitor, "Cris", cris.Value.ToJson(), "The Cris commands", cris.Value.ToMarkdown() );
    }
}
