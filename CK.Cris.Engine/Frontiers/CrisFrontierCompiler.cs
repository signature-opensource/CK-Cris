using CK.Core;
using CK.Cris;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CK.Setup.Cris;

/// <summary>
/// Compiles the frontiers of an App into Poco type sets, with its types: a product of the engine of
/// <see cref="CrisDirectory"/> (see <see cref="CrisFrontiers"/> for the named frontiers). The type set of a frontier is
/// the union of its <c>"Types"</c>, the closure computed by the Poco type system, minus its <c>"ExcludedTypes"</c> and
/// the types that require them (<see cref="IPocoTypeSet.IncludeAndExclude"/>):
/// <list type="bullet">
///   <item>"AllExchangeable" is every exchangeable Poco type, "None" is nothing, a named frontier is its own set;</item>
///   <item>a type is an exchangeable Poco type of the App (a private command or event is an error: it never travels);</item>
///   <item>a glob <c>"*, Assembly"</c> is the exchangeable Poco families (one of their interfaces is in the assembly),
///   named records and enums of the assembly, but the private commands and events (a glob takes the public and the
///   internal ones: the channel applies its own rules).</item>
/// </list>
/// A named frontier is compiled once, in the Apps that reference it only.
/// </summary>
public sealed class CrisFrontierCompiler
{
    readonly IPocoTypeSystem _typeSystem;
    readonly Func<IPrimaryPocoType, bool> _isPrivate;
    readonly CrisFrontiers _frontiers;
    readonly Dictionary<string, IPocoTypeSet?> _named;
    Dictionary<(string TypeName, string Assembly), IPocoType>? _types;

    internal CrisFrontierCompiler( IPocoTypeSystem typeSystem, CrisTypeRegistry registry, CrisFrontiers frontiers )
        : this( typeSystem, frontiers, p => registry.Find( p ) is CrisType c && CrisDirectoryCode.GetExposure( c ) == CrisExposure.Private )
    {
    }

    /// <summary>
    /// Initializes a compiler outside an engine run (the configurator's plugin compiles the frontiers of an App with the
    /// Poco type system that its host builds): the Cris types are the commands and the events of the type system, and their
    /// exposure is read on their interfaces (<see cref="CrisType.GetExposure(IPrimaryPocoType)"/>).
    /// </summary>
    /// <param name="typeSystem">The Poco type system of the App.</param>
    /// <param name="frontiers">The named frontiers of the App.</param>
    public CrisFrontierCompiler( IPocoTypeSystem typeSystem, CrisFrontiers frontiers )
        : this( typeSystem, frontiers, p => CrisType.IsCrisType( p ) && CrisType.GetExposure( p ) == CrisExposure.Private )
    {
    }

    CrisFrontierCompiler( IPocoTypeSystem typeSystem, CrisFrontiers frontiers, Func<IPrimaryPocoType, bool> isPrivate )
    {
        Throw.CheckNotNullArgument( typeSystem );
        Throw.CheckNotNullArgument( frontiers );
        _typeSystem = typeSystem;
        _isPrivate = isPrivate;
        _frontiers = frontiers;
        _named = new Dictionary<string, IPocoTypeSet?>( StringComparer.OrdinalIgnoreCase );
    }

    /// <summary>
    /// Gets the named frontiers of the App.
    /// </summary>
    public CrisFrontiers Frontiers => _frontiers;

    /// <summary>
    /// Gets the Poco type system of the App.
    /// </summary>
    public IPocoTypeSystem TypeSystem => _typeSystem;

    /// <summary>
    /// Gets the type set of a name: "AllExchangeable", "None" or a named frontier.
    /// </summary>
    /// <param name="monitor">The monitor that receives the errors.</param>
    /// <param name="name">The name.</param>
    /// <returns>The type set, null on error (an unknown name, an invalid named frontier).</returns>
    public IPocoTypeSet? TryCompile( IActivityMonitor monitor, string name )
    {
        Throw.CheckNotNullArgument( monitor );
        Throw.CheckNotNullOrWhiteSpaceArgument( name );
        if( name.Equals( CrisFrontiers.AllExchangeableName, StringComparison.OrdinalIgnoreCase ) ) return _typeSystem.SetManager.AllExchangeable;
        if( name.Equals( CrisFrontiers.NoneName, StringComparison.OrdinalIgnoreCase ) ) return _typeSystem.SetManager.EmptyExchangeable;
        if( _named.TryGetValue( name, out var set ) )
        {
            // A named frontier that failed has logged its errors already.
            if( set == null ) monitor.Error( $"The frontier '{name}' is invalid (see the previous errors)." );
            return set;
        }
        if( !_frontiers.Named.TryGetValue( name, out var f ) )
        {
            monitor.Error( $"Unknown frontier '{name}': the names are \"{CrisFrontiers.AllExchangeableName}\", \"{CrisFrontiers.NoneName}\" and the named frontiers of the App (\"Cris:Frontiers\")." );
            return null;
        }
        // The named frontiers have no cycle (CrisFrontiers): a reference is compiled before its referencer.
        _named.Add( name, null );
        set = TryCompile( monitor, f );
        _named[name] = set;
        return set;
    }

    /// <summary>
    /// Gets the type set of a frontier.
    /// </summary>
    /// <param name="monitor">The monitor that receives the errors.</param>
    /// <param name="frontier">The frontier.</param>
    /// <returns>The type set, null on error.</returns>
    public IPocoTypeSet? TryCompile( IActivityMonitor monitor, CrisFrontier frontier ) => TryCompile( monitor, frontier, null );

    /// <summary>
    /// Gets the type set of a frontier and says which entry each problem is about: the configurator's plugin reports
    /// them on their entries.
    /// </summary>
    /// <param name="monitor">The monitor that receives the errors that are not about one entry.</param>
    /// <param name="frontier">The frontier.</param>
    /// <param name="entryProblem">
    /// Receives the problems of the entries (the entry, its level and the message, about the entry: it doesn't repeat the
    /// path of the frontier) instead of the monitor, and then every entry is checked (an unknown name doesn't stop the
    /// check of the others). Null to log them on the monitor (prefixed by the path of the frontier).
    /// </param>
    /// <returns>The type set, null on error.</returns>
    public IPocoTypeSet? TryCompile( IActivityMonitor monitor, CrisFrontier frontier, Action<CrisFrontierEntry, LogLevel, string>? entryProblem )
    {
        Throw.CheckNotNullArgument( monitor );
        Throw.CheckNotNullArgument( frontier );
        var report = entryProblem ?? (( e, level, message ) => monitor.Log( level, $"'{frontier.Path}': {message}" ));
        bool namesOk = entryProblem == null
                        ? _frontiers.CheckNames( monitor, frontier )
                        : _frontiers.CheckNames( monitor, frontier, ( e, message ) => entryProblem( e, LogLevel.Error, message ) );
        if( !namesOk && entryProblem == null ) return null;
        if( namesOk && frontier.Name is string name ) return TryCompile( monitor, name );
        var include = Resolve( monitor, frontier, frontier.Types, report );
        var exclude = Resolve( monitor, frontier, frontier.ExcludedTypes, report );
        if( !namesOk || include == null || exclude == null ) return null;
        return _typeSystem.SetManager.EmptyExchangeable.IncludeAndExclude( include, exclude );
    }

    // The types of entries, null on error.
    List<IPocoType>? Resolve( IActivityMonitor monitor,
                              CrisFrontier frontier,
                              IReadOnlyList<CrisFrontierEntry> entries,
                              Action<CrisFrontierEntry, LogLevel, string> entryProblem )
    {
        var result = new List<IPocoType>();
        bool success = true;
        foreach( var e in entries )
        {
            switch( e.Kind )
            {
                case CrisFrontierEntryKind.Name:
                    // An unknown name has been reported by CheckNames.
                    if( !CrisFrontiers.IsReservedName( e.Text ) && !_frontiers.Named.ContainsKey( e.Text ) )
                    {
                        success = false;
                        break;
                    }
                    var set = TryCompile( monitor, e.Text );
                    if( set == null ) success = false;
                    else result.AddRange( set.NonNullableTypes );
                    break;
                case CrisFrontierEntryKind.Type:
                    var t = FindType( e.TypeName!, e.AssemblyName! );
                    if( t == null )
                    {
                        entryProblem( e, LogLevel.Error, $"'{e.Text}' is not a Poco type of the App." );
                        success = false;
                    }
                    else if( !_typeSystem.SetManager.AllExchangeable.Contains( t ) )
                    {
                        entryProblem( e, LogLevel.Error, $"'{e.Text}' is not exchangeable (it is [NotExchangeable] or [NotSerializable], or one of its fields is)." );
                        success = false;
                    }
                    else if( IsPrivate( t ) )
                    {
                        entryProblem( e, LogLevel.Error, $"'{e.Text}' is [Private]: it never travels." );
                        success = false;
                    }
                    else result.Add( t );
                    break;
                case CrisFrontierEntryKind.Glob:
                    int count = result.Count;
                    result.AddRange( Glob( e.AssemblyName! ) );
                    if( result.Count == count )
                    {
                        entryProblem( e, LogLevel.Warn, $"'{e.Text}' matches no exchangeable Poco type of the App." );
                    }
                    break;
            }
        }
        return success ? result : null;
    }

    /// <summary>
    /// Finds the Poco type that an entry of kind <see cref="CrisFrontierEntryKind.Type"/> names (a secondary interface of
    /// a family is its own type).
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <returns>The Poco type, null when the App has none of this name.</returns>
    public IPocoType? FindType( CrisFrontierEntry entry )
    {
        Throw.CheckArgument( entry.Kind == CrisFrontierEntryKind.Type );
        return FindType( entry.TypeName!, entry.AssemblyName! );
    }

    /// <summary>
    /// Gets the exchangeable Poco types that the glob of an assembly (<c>"*, Assembly"</c>) brings: the exchangeable Poco
    /// families (one of their interfaces is in the assembly), named records and enums of the assembly, but the private
    /// commands and events.
    /// </summary>
    /// <param name="assembly">The name of the assembly.</param>
    /// <returns>The types.</returns>
    public IEnumerable<IPocoType> GetGlobTypes( string assembly ) => Glob( assembly );

    // The exchangeable Poco families (one of their interfaces is in the assembly), named records and enums of an assembly,
    // but the private commands and events.
    IEnumerable<IPocoType> Glob( string assembly )
    {
        foreach( var t in _typeSystem.SetManager.AllExchangeable.NonNullableTypes )
        {
            bool match = t switch
            {
                IPrimaryPocoType p => IsIn( p.Type, assembly ) || p.SecondaryTypes.Any( s => IsIn( s.Type, assembly ) ),
                _ => t.Kind is PocoTypeKind.Record or PocoTypeKind.Enum && IsIn( t.Type, assembly )
            };
            if( match && !IsPrivate( t ) ) yield return t;
        }

        static bool IsIn( Type t, string assembly ) => assembly.Equals( t.Assembly.GetName().Name, StringComparison.OrdinalIgnoreCase );
    }

    bool IsPrivate( IPocoType t )
    {
        var primary = t switch { IPrimaryPocoType p => p, ISecondaryPocoType s => s.PrimaryPocoType, _ => null };
        return primary != null && _isPrivate( primary.NonNullable );
    }

    // A Poco type by its full name (the '+' of a nested type can be written '.') and its assembly. A secondary interface
    // of a family is its own type (the set includes its family).
    IPocoType? FindType( string typeName, string assembly )
    {
        if( _types == null )
        {
            _types = new Dictionary<(string, string), IPocoType>( NameComparer.Instance );
            foreach( var t in _typeSystem.AllNonNullableTypes )
            {
                if( t.Type.FullName is string n ) _types.TryAdd( (n.Replace( '+', '.' ), t.Type.Assembly.GetName().Name ?? ""), t );
                if( t is IPrimaryPocoType p )
                {
                    foreach( var s in p.SecondaryTypes )
                    {
                        if( s.Type.FullName is string sn ) _types.TryAdd( (sn.Replace( '+', '.' ), s.Type.Assembly.GetName().Name ?? ""), s );
                    }
                }
            }
        }
        return _types.GetValueOrDefault( (typeName.Replace( '+', '.' ), assembly) );
    }

    sealed class NameComparer : IEqualityComparer<(string TypeName, string Assembly)>
    {
        public static readonly NameComparer Instance = new();

        // A type name is case sensitive, an assembly name is not.
        public bool Equals( (string TypeName, string Assembly) x, (string TypeName, string Assembly) y )
            => x.TypeName.Equals( y.TypeName, StringComparison.Ordinal ) && x.Assembly.Equals( y.Assembly, StringComparison.OrdinalIgnoreCase );

        public int GetHashCode( (string TypeName, string Assembly) n )
            => HashCode.Combine( n.TypeName.GetHashCode( StringComparison.Ordinal ), n.Assembly.GetHashCode( StringComparison.OrdinalIgnoreCase ) );
    }
}
