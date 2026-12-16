using CK.Core;
using CK.Cris;
using System.Collections.Generic;

[assembly: CK.Setup.AppBuilderContributor( typeof( CK.Setup.Cris.CrisAppBuilderContributor ) )]

namespace CK.Setup.Cris;

/// <summary>
/// Checks the named frontiers of each App (<c>"Cris:Frontiers"</c>, see <see cref="CrisConfiguration.Frontiers"/>) when
/// the App builder reads the "ckonf.jsonc": their syntax, the names that they reference, no cycle (see
/// <see cref="CrisFrontiers"/>). So the errors show when the configurator saves. Their types are checked by the engine
/// (they need the Poco type system of the App).
/// <para>
/// The contributors of the channels take this one in their constructor to check the names of their frontiers
/// (<see cref="GetFrontiers(AppConfiguration)"/>).
/// </para>
/// </summary>
public sealed class CrisAppBuilderContributor : IAppBuilderContributor
{
    /// <summary>
    /// The path of the named frontiers in the configuration of an App.
    /// </summary>
    public const string FrontiersPath = "Cris:Frontiers";

    readonly Dictionary<AppConfiguration, CrisFrontiers> _frontiers = new();

    /// <summary>
    /// Gets the named frontiers of an App (empty when it has none, or when they are invalid: the error is logged).
    /// </summary>
    /// <param name="app">The App.</param>
    /// <returns>The named frontiers.</returns>
    public CrisFrontiers GetFrontiers( AppConfiguration app ) => _frontiers.GetValueOrDefault( app ) ?? CrisFrontiers.Empty;

    /// <inheritdoc />
    public bool Contribute( IActivityMonitor monitor, AppBuilderContext context )
    {
        bool success = true;
        foreach( var a in context.Apps )
        {
            var frontiers = CrisFrontiers.TryRead( monitor, a.Configuration.TryGetSection( FrontiersPath ) );
            if( frontiers == null ) success = false;
            else _frontiers[a] = frontiers;
        }
        return success;
    }
}
