using CK.Core;
using CK.Cris;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CK.Setup.Cris;

/// <summary>
/// The named frontiers of an App (the <c>"Frontiers"</c> of the "Cris" configurable singleton, see
/// <see cref="CrisConfiguration.Frontiers"/>), checked: each one is a valid <see cref="CrisFrontier"/>, its names are
/// "AllExchangeable", "None" or another named frontier, and no named frontier references itself (directly or not).
/// <para>
/// The App builder checks them when it reads the "ckonf.jsonc" (<see cref="CrisAppBuilderContributor"/>), the engine
/// compiles the ones that the App references (<see cref="CrisFrontierCompiler"/>).
/// </para>
/// </summary>
public sealed class CrisFrontiers
{
    /// <summary>
    /// The reserved name of the frontier that lets every exchangeable Poco type through.
    /// </summary>
    public const string AllExchangeableName = "AllExchangeable";

    /// <summary>
    /// The reserved name of the frontier that lets nothing through.
    /// </summary>
    public const string NoneName = "None";

    /// <summary>
    /// The prefix of the names of the run time filters of the frontiers: "Frontier:{Name}" for a named frontier.
    /// </summary>
    public const string FilterPrefix = "Frontier:";

    readonly Dictionary<string, CrisFrontier> _named;

    /// <summary>
    /// No named frontier.
    /// </summary>
    public static readonly CrisFrontiers Empty = new CrisFrontiers( new Dictionary<string, CrisFrontier>( StringComparer.OrdinalIgnoreCase ) );

    CrisFrontiers( Dictionary<string, CrisFrontier> named )
    {
        _named = named;
    }

    /// <summary>
    /// Gets the named frontiers, by name (case insensitive).
    /// </summary>
    public IReadOnlyDictionary<string, CrisFrontier> Named => _named;

    /// <summary>
    /// Gets whether a name is "AllExchangeable" or "None" (case insensitive).
    /// </summary>
    /// <param name="name">The name.</param>
    /// <returns>True for a reserved name.</returns>
    public static bool IsReservedName( string name ) => name.Equals( AllExchangeableName, StringComparison.OrdinalIgnoreCase )
                                                         || name.Equals( NoneName, StringComparison.OrdinalIgnoreCase );

    /// <summary>
    /// Gets the name of the run time filter of a name: a reserved name is its own filter ("AllExchangeable", "None"), a
    /// named frontier is "Frontier:{Name}" (as the named frontier writes its name).
    /// </summary>
    /// <param name="name">A reserved name or the name of a named frontier.</param>
    /// <returns>The name of the filter.</returns>
    public string GetFilterName( string name )
    {
        if( name.Equals( AllExchangeableName, StringComparison.OrdinalIgnoreCase ) ) return AllExchangeableName;
        if( name.Equals( NoneName, StringComparison.OrdinalIgnoreCase ) ) return NoneName;
        return FilterPrefix + (_named.TryGetValue( name, out var f ) ? f.Path[(f.Path.LastIndexOf( ':' ) + 1)..] : name);
    }

    /// <summary>
    /// Reads the named frontiers of an App.
    /// </summary>
    /// <param name="monitor">The monitor that receives the errors.</param>
    /// <param name="path">The configuration path of the <c>"Frontiers"</c> (for the messages and the paths of the frontiers).</param>
    /// <param name="frontiers">The named frontiers (null or empty when there is none).</param>
    /// <returns>The named frontiers, null on error.</returns>
    public static CrisFrontiers? TryRead( IActivityMonitor monitor, string path, IReadOnlyDictionary<string, CrisFrontierConfiguration>? frontiers )
    {
        Throw.CheckNotNullArgument( monitor );
        if( frontiers == null || frontiers.Count == 0 ) return Empty;
        bool success = true;
        var named = new Dictionary<string, CrisFrontier>( StringComparer.OrdinalIgnoreCase );
        foreach( var (name, model) in frontiers )
        {
            var entryPath = $"{path}:{name}";
            if( IsReservedName( name ) )
            {
                monitor.Error( $"'{entryPath}': \"{AllExchangeableName}\" and \"{NoneName}\" are reserved names, they can't be named frontiers." );
                success = false;
                continue;
            }
            if( CrisFrontier.TryParseEntry( name, out _ ) is not { Kind: CrisFrontierEntryKind.Name } )
            {
                monitor.Error( $"'{entryPath}': '{name}' is not a valid frontier name (a name has no white space, no ':', no '*' and no ',')." );
                success = false;
                continue;
            }
            var f = CrisFrontier.Create( monitor, entryPath, model );
            if( f == null ) success = false;
            else named.Add( name, f );
        }
        if( !success ) return null;
        var result = new CrisFrontiers( named );
        foreach( var f in named.Values ) success &= result.CheckNames( monitor, f );
        return success && result.CheckCycles( monitor ) ? result : null;
    }

    /// <summary>
    /// Checks the names that a frontier references: "AllExchangeable", "None" or a named frontier.
    /// </summary>
    /// <param name="monitor">The monitor that receives the errors.</param>
    /// <param name="frontier">The frontier.</param>
    /// <returns>True when every name is known, false otherwise.</returns>
    public bool CheckNames( IActivityMonitor monitor, CrisFrontier frontier ) => CheckNames( monitor, frontier, null );

    /// <summary>
    /// Checks the names that a frontier references and says which entry each error is about (the configurator's plugin
    /// reports them on their entries).
    /// </summary>
    /// <param name="monitor">The monitor that receives the errors when <paramref name="entryError"/> is null.</param>
    /// <param name="frontier">The frontier.</param>
    /// <param name="entryError">
    /// Receives the entries that are unknown names and the message (about the entry: it doesn't repeat the path of the
    /// frontier), instead of the monitor.
    /// </param>
    /// <returns>True when every name is known, false otherwise.</returns>
    public bool CheckNames( IActivityMonitor monitor, CrisFrontier frontier, Action<CrisFrontierEntry, string>? entryError )
    {
        Throw.CheckNotNullArgument( monitor );
        Throw.CheckNotNullArgument( frontier );
        bool success = true;
        foreach( var e in frontier.Types.Concat( frontier.ExcludedTypes ).Where( e => e.Kind == CrisFrontierEntryKind.Name ) )
        {
            var name = e.Text;
            if( IsReservedName( name ) || _named.ContainsKey( name ) ) continue;
            var known = _named.Count > 0 ? $"\"Cris:Frontiers\": {_named.Keys.Order( StringComparer.OrdinalIgnoreCase ).Select( n => $"\"{n}\"" ).Concatenate()}" : "\"Cris:Frontiers\" has none";
            var names = $"The names are \"{AllExchangeableName}\", \"{NoneName}\" and the named frontiers of the App ({known}); a type is written with its assembly (\"Namespace.IMyCommand, Assembly\").";
            if( entryError != null ) entryError( e, $"'{name}' is an unknown frontier. {names}" );
            else monitor.Error( $"'{frontier.Path}' references the unknown frontier '{name}'. {names}" );
            success = false;
        }
        return success;
    }

    bool CheckCycles( IActivityMonitor monitor )
    {
        // 0: not visited, 1: on the path, 2: done.
        var state = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
        var path = new List<string>();
        foreach( var name in _named.Keys )
        {
            if( !Visit( name ) ) return false;
        }
        return true;

        bool Visit( string name )
        {
            if( !_named.TryGetValue( name, out var f ) ) return true;
            var s = state.GetValueOrDefault( name );
            if( s == 2 ) return true;
            if( s == 1 )
            {
                var cycle = path.SkipWhile( n => !n.Equals( name, StringComparison.OrdinalIgnoreCase ) ).Append( name );
                monitor.Error( $"The named frontiers reference themselves: {string.Join( " -> ", cycle )}." );
                return false;
            }
            state[name] = 1;
            path.Add( name );
            foreach( var r in f.ReferencedNames )
            {
                if( !Visit( r ) ) return false;
            }
            path.RemoveAt( path.Count - 1 );
            state[name] = 2;
            return true;
        }
    }
}
