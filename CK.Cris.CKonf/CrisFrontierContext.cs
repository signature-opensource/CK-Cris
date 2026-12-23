using CK.Core;

namespace CK.Setup.Cris;

/// <summary>
/// The frontiers of an App for the analyzers of the frontiers: its named frontiers ("Cris:Frontiers") and the compiler on
/// its Poco type system, computed once per App (<see cref="ICKonfApp.GetOrAdd{T}"/>) and shared by the analyzers of the
/// downstream packages (the frontiers of the clients, of the channels).
/// </summary>
public sealed class CrisFrontierContext
{
    CrisFrontierContext( IActivityMonitor monitor, ICKonfApp app )
    {
        using( monitor.CollectEntries( out var errors ) )
        {
            Frontiers = CrisAppBuilderContributor.ReadFrontiers( monitor, app.Configuration );
            if( Frontiers == null )
            {
                Error = $"The named frontiers of the App ('{app.Configuration.Path}:{CrisAppBuilderContributor.FrontiersPath}') are invalid: the entries are not checked.";
                return;
            }
        }
        var typeSystem = app.GetPocoTypeSystem( monitor );
        if( typeSystem == null )
        {
            Error = "The Poco type system of the App can't be built: the entries are not checked.";
            return;
        }
        Compiler = new CrisFrontierCompiler( typeSystem, Frontiers );
    }

    /// <summary>
    /// Gets the context of an App.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="app">The App.</param>
    /// <returns>The context of the App.</returns>
    public static CrisFrontierContext Get( IActivityMonitor monitor, ICKonfApp app ) => app.GetOrAdd( monitor, static ( m, a ) => new CrisFrontierContext( m, a ) );

    /// <summary>
    /// Gets the named frontiers of the App. Null when they are invalid (see <see cref="Error"/>).
    /// </summary>
    public CrisFrontiers? Frontiers { get; }

    /// <summary>
    /// Gets the compiler of the frontiers. Null on error (see <see cref="Error"/>).
    /// </summary>
    public CrisFrontierCompiler? Compiler { get; }

    /// <summary>
    /// Gets why the frontiers can't be compiled: the named frontiers are invalid, or the Poco type system can't be built.
    /// </summary>
    public string? Error { get; }
}
