using CK.Core;
using Microsoft.Extensions.Configuration;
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
    /// <param name="frontiers">The <c>"Frontiers"</c> section (null when there is none).</param>
    /// <returns>The named frontiers, null on error.</returns>
    public static CrisFrontiers? TryRead( IActivityMonitor monitor, IConfigurationSection? frontiers )
    {
        Throw.CheckNotNullArgument( monitor );
        if( frontiers == null ) return Empty;
        var children = frontiers.GetChildren().ToList();
        if( children.Count == 0 )
        {
            // An empty object is an empty value.
            if( string.IsNullOrEmpty( frontiers.Value ) ) return Empty;
            monitor.Error( $"'{frontiers.Path}' must be an object: a frontier value by name." );
            return null;
        }
        bool success = true;
        var named = new Dictionary<string, CrisFrontier>( StringComparer.OrdinalIgnoreCase );
        foreach( var c in children )
        {
            if( IsReservedName( c.Key ) )
            {
                monitor.Error( $"'{c.Path}': \"{AllExchangeableName}\" and \"{NoneName}\" are reserved names, they can't be named frontiers." );
                success = false;
                continue;
            }
            if( CrisFrontier.TryParseEntry( c.Key, out _ ) is not { Kind: CrisFrontierEntryKind.Name } )
            {
                monitor.Error( $"'{c.Path}': '{c.Key}' is not a valid frontier name (a name has no white space, no ':', no '*' and no ',')." );
                success = false;
                continue;
            }
            var f = CrisFrontier.TryParse( monitor, c );
            if( f == null ) success = false;
            else named.Add( c.Key, f );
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
    public bool CheckNames( IActivityMonitor monitor, CrisFrontier frontier )
    {
        Throw.CheckNotNullArgument( monitor );
        Throw.CheckNotNullArgument( frontier );
        bool success = true;
        foreach( var name in frontier.ReferencedNames )
        {
            if( IsReservedName( name ) || _named.ContainsKey( name ) ) continue;
            var known = _named.Count > 0 ? $"\"Cris:Frontiers\": {_named.Keys.Order( StringComparer.OrdinalIgnoreCase ).Select( n => $"\"{n}\"" ).Concatenate()}" : "\"Cris:Frontiers\" has none";
            monitor.Error( $"'{frontier.Path}' references the unknown frontier '{name}'. The names are \"{AllExchangeableName}\", \"{NoneName}\" and the named frontiers of the App ({known}); a type is written with its assembly (\"Namespace.IMyCommand, Assembly\")." );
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
