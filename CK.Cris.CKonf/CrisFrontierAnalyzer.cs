using CK.Core;
using CK.Cris;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CK.Setup.Cris;

/// <summary>
/// Analyzes a frontier (<see cref="CrisFrontierConfiguration"/>) as the build reads and compiles it:
/// <list type="bullet">
///   <item>its entries (<see cref="CrisFrontierEntryKind"/>): a name (a reserved one or a named frontier of the App), a type
///   (its Poco type in the App) or the glob of an assembly (the count of its types);</item>
///   <item>its problems, on the path of their entry: an invalid entry, an unknown name or type (fix: "RemoveEntry"), a type
///   that is not exchangeable or that is [Private], a glob that matches nothing;</item>
///   <item>the preview "Commands": the commands of the compiled frontier (its closure, minus its exclusions and the types
///   that require them: <see cref="CrisFrontierCompiler"/>).</item>
/// </list>
/// The analyzers of downstream packages complete the report when the frontier is the one of a client or a channel.
/// </summary>
public sealed class CrisFrontierAnalyzer : ICKonfSectionAnalyzer
{
    /// <summary>
    /// The name of the preview group of the commands of the frontier.
    /// </summary>
    public const string CommandsPreview = "Commands";

    /// <inheritdoc />
    public void Analyze( IActivityMonitor monitor, CKonfSection section, CKonfReport report )
    {
        // The entries, one by one: an invalid one is reported on its path.
        var paths = new Dictionary<CrisFrontierEntry, string>( ReferenceEqualityComparer.Instance );
        var typesPaths = ReadEntryPaths( section, "Types", report, out bool validTypes );
        var excludedPaths = ReadEntryPaths( section, "ExcludedTypes", report, out bool validExcluded );
        if( !validTypes || !validExcluded ) return;

        // The frontier, as the build reads it.
        CrisFrontier? frontier;
        using( monitor.CollectEntries( out var errors ) )
        {
            frontier = CrisFrontier.TryRead( monitor, section.Value );
            if( frontier == null )
            {
                foreach( var e in errors ) report.AddProblem( section.Path, LogLevel.Error, e.Text );
                return;
            }
        }
        for( int i = 0; i < frontier.Types.Count; i++ ) paths.Add( frontier.Types[i], typesPaths[i] );
        for( int i = 0; i < frontier.ExcludedTypes.Count; i++ ) paths.Add( frontier.ExcludedTypes[i], excludedPaths[i] );

        // The context of the App: its named frontiers and the compiler on its Poco type system.
        var context = section.App.GetOrAdd( monitor, static ( m, app ) => new FrontierContext( m, app ) );
        if( context.Error != null )
        {
            report.AddProblem( section.Path, LogLevel.Warn, context.Error );
            foreach( var (e, path) in paths ) report.AddEntry( path, e.Kind.ToString(), state: CKonfEntryState.Unknown );
            return;
        }
        var compiler = context.Compiler!;
        var frontiers = context.Frontiers!;

        // The problems of the entries, as the build finds them.
        var problems = new Dictionary<CrisFrontierEntry, (LogLevel Level, string Message)>( ReferenceEqualityComparer.Instance );
        IPocoTypeSet? set;
        using( monitor.CollectEntries( out var errors ) )
        {
            set = compiler.TryCompile( monitor, frontier, ( e, level, message ) => problems.TryAdd( e, (level, message) ) );
            // The errors that are not about an entry of this frontier (a named frontier that it references is invalid).
            foreach( var e in errors ) report.AddProblem( section.Path, LogLevel.Error, e.Text );
        }
        foreach( var (e, path) in paths )
        {
            problems.TryGetValue( e, out var problem );
            var (detail, known) = Describe( compiler, frontiers, e );
            var state = !known
                        ? CKonfEntryState.Unknown
                        : problem.Level == LogLevel.Error ? CKonfEntryState.Refused : CKonfEntryState.Known;
            report.AddEntry( path, e.Kind.ToString(), detail, state );
            if( problem.Message != null )
            {
                if( state == CKonfEntryState.Unknown ) report.AddProblem( path, problem.Level, problem.Message, CKonfReport.RemoveEntryFix );
                else report.AddProblem( path, problem.Level, problem.Message );
            }
        }
        if( set == null ) return;
        foreach( var c in set.NonNullableTypes.OfType<IPrimaryPocoType>()
                                              .Where( CrisType.IsCommand )
                                              .OrderBy( c => c.Type.Assembly.GetName().Name, StringComparer.Ordinal )
                                              .ThenBy( c => c.ExternalOrCSharpName, StringComparer.Ordinal ) )
        {
            report.AddPreview( CommandsPreview,
                               c.ExternalOrCSharpName,
                               $"{c.Type.ToCSharpName( withNamespace: true, typeDeclaration: false )}, {c.Type.Assembly.GetName().Name} ({CrisType.GetExposure( c )})" );
        }
    }

    // The paths of the entries of a list, in the order of the list ("Types:0", "Types:1"...), with the problems of the
    // invalid ones.
    static List<string> ReadEntryPaths( CKonfSection section, string key, CKonfReport report, out bool valid )
    {
        valid = true;
        var paths = new List<string>();
        var list = section.Value.TryGetSection( key );
        if( list == null ) return paths;
        foreach( var (c, index) in list.GetChildren()
                                       .Select( c => (c, Index: int.TryParse( c.Key, NumberStyles.None, CultureInfo.InvariantCulture, out var i ) ? i : -1) )
                                       .Where( x => x.Index >= 0 )
                                       .OrderBy( x => x.Index ) )
        {
            paths.Add( c.Path );
            if( string.IsNullOrWhiteSpace( c.Value ) )
            {
                report.AddEntry( c.Path, "Invalid", state: CKonfEntryState.Refused );
                report.AddProblem( c.Path, LogLevel.Error, $"'{c.Path}' is empty: a frontier entry is a name, a type (\"Namespace.IMyCommand, Assembly\") or the glob of an assembly (\"*, Assembly\").", CKonfReport.RemoveEntryFix );
                valid = false;
            }
            else if( CrisFrontier.TryParseEntry( c.Value, out var error ) == null )
            {
                report.AddEntry( c.Path, "Invalid", state: CKonfEntryState.Refused );
                report.AddProblem( c.Path, LogLevel.Error, error! );
                valid = false;
            }
        }
        return paths;
    }

    static (string? Detail, bool Known) Describe( CrisFrontierCompiler compiler, CrisFrontiers frontiers, CrisFrontierEntry e )
    {
        switch( e.Kind )
        {
            case CrisFrontierEntryKind.Name:
                if( e.Text.Equals( CrisFrontiers.AllExchangeableName, StringComparison.OrdinalIgnoreCase ) ) return ("Every exchangeable type.", true);
                if( e.Text.Equals( CrisFrontiers.NoneName, StringComparison.OrdinalIgnoreCase ) ) return ("Nothing.", true);
                return frontiers.Named.TryGetValue( e.Text, out var named )
                        ? ($"The named frontier {named}.", true)
                        : (null, false);
            case CrisFrontierEntryKind.Type:
                var t = compiler.FindType( e );
                if( t == null ) return (null, false);
                var primary = t switch { IPrimaryPocoType p => p, ISecondaryPocoType s => s.PrimaryPocoType, _ => null };
                return primary != null && CrisType.IsCrisType( primary )
                        ? ($"{(CrisType.IsCommand( primary ) ? "Command" : "Event")} ({CrisType.GetExposure( primary )}).", true)
                        : ($"{t.Kind}.", true);
            default:
                int count = compiler.GetGlobTypes( e.AssemblyName! ).Count();
                return ($"{count} exchangeable type{(count > 1 ? "s" : "")}.", true);
        }
    }

    // The frontiers of an App: its named frontiers ("Cris:Frontiers") and the compiler on its Poco type system.
    sealed class FrontierContext
    {
        public FrontierContext( IActivityMonitor monitor, ICKonfApp app )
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

        public CrisFrontiers? Frontiers { get; }

        public CrisFrontierCompiler? Compiler { get; }

        public string? Error { get; }
    }
}
