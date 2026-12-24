using CK.Core;
using CK.Cris;
using CK.Setup;
using CK.Setup.Cris;
using CK.TypeCache;
using NUnit.Framework;
using Shouldly;
using System.Linq;
using static CK.Testing.MonitorTestHelper;

namespace CK.Cris.CKonf.Tests;

public partial interface IPingCommand : ICommand
{
}

[Internal]
public partial interface IAdminCommand : ICommand
{
}

[Private]
public partial interface ISecretCommand : ICommand
{
}

public partial interface IResultData : IPoco
{
    string Name { get; set; }
}

public partial interface IGetDataCommand : ICommand<IResultData>
{
}

[TestFixture]
public class CrisFrontierAnalyzerTests
{
    const string Asm = "CK.Cris.CKonf.Tests";
    const string NS = "CK.Cris.CKonf.Tests";

    static CKonfHost? _host;
    static ICKonfApp? _app;

    static (CKonfHost Host, ICKonfApp App) GetApp()
    {
        if( _host == null )
        {
            var config = new EngineConfiguration();
            config.FirstBinPath.Path = TestHelper.BinFolder;
            config.FirstBinPath.DiscoverAssembliesFromPath = true;
            var assemblies = AssemblyCache.Run( TestHelper.Monitor, config );
            assemblies.Success.ShouldBeTrue();
            _host = CKonfHost.Create( TestHelper.Monitor, assemblies );
            var engine = new EngineConfiguration();
            engine.FirstBinPath.Path = TestHelper.BinFolder;
            engine.FirstBinPath.Types.Add( typeof( IPingCommand ) );
            engine.FirstBinPath.Types.Add( typeof( IAdminCommand ) );
            engine.FirstBinPath.Types.Add( typeof( ISecretCommand ) );
            engine.FirstBinPath.Types.Add( typeof( IGetDataCommand ) );
            engine.FirstBinPath.Types.Add( typeof( IResultData ) );
            _app = _host.CreateApp( TestHelper.Monitor,
                                    "$App",
                                    Section( "Apps:$App", $$"""{ "Cris": { "Frontiers": { "Shared": { "Types": [ "{{NS}}.IPingCommand, {{Asm}}" ] } } } }""" ),
                                    engine ).ShouldNotBeNull();
        }
        return (_host, _app!);
    }

    static CKonfReport Analyze( string json )
    {
        var (host, app) = GetApp();
        return host.Analyze( TestHelper.Monitor, new CKonfSection( Section( "Apps:$App:F", json ), typeof( CrisFrontierConfiguration ), null, app ) );
    }

    static string[] Commands( CKonfReport report ) => report.Previews.Where( p => p.Group == CrisFrontierAnalyzer.CommandsPreview ).Select( p => p.Text ).ToArray();

    [Test]
    public void the_plugin_analyzes_the_frontiers()
    {
        var (host, _) = GetApp();
        host.GetAnalyzers( typeof( CrisFrontierConfiguration ) ).ShouldContain( a => a is CrisFrontierAnalyzer );
    }

    [Test]
    public void the_preview_is_the_compiled_frontier()
    {
        // The glob: the exchangeable Pocos of the assembly, but the private commands.
        var report = Analyze( $$"""{ "Types": [ "*, {{Asm}}" ] }""" );
        report.Problems.ShouldBeEmpty();
        Commands( report ).ShouldBe( [$"{NS}.IAdminCommand", $"{NS}.IGetDataCommand", $"{NS}.IPingCommand"], ignoreOrder: true );
        report.Entries.Single().ShouldSatisfyAllConditions( e => e.Path.ShouldBe( "Apps:$App:F:Types:0" ),
                                                             e => e.Kind.ShouldBe( "Glob" ),
                                                             e => e.Detail.ShouldBe( "4 exchangeable types." ),
                                                             e => e.State.ShouldBe( CKonfEntryState.Known ) );
        report.Previews.Single( p => p.Group == CrisFrontierAnalyzer.CommandsPreview && p.Text == $"{NS}.IAdminCommand" ).Detail.ShouldBe( $"{NS}.IAdminCommand, {Asm} (Internal)" );

        // A named frontier and an exclusion.
        report = Analyze( $$"""{ "Types": [ "Shared", "{{NS}}.IGetDataCommand, {{Asm}}" ], "ExcludedTypes": [ "{{NS}}.IPingCommand, {{Asm}}" ] }""" );
        report.Problems.ShouldBeEmpty();
        Commands( report ).ShouldBe( [$"{NS}.IGetDataCommand"] );
        report.Entries.Select( e => (e.Path, e.Kind, e.Detail) ).ShouldBe( [
            ("Apps:$App:F:Types:0", "Name", $$"""The named frontier { "Types": [ "{{NS}}.IPingCommand, {{Asm}}" ] }."""),
            ("Apps:$App:F:Types:1", "Type", "Command (Public)."),
            ("Apps:$App:F:ExcludedTypes:0", "Type", "Command (Public).") ], ignoreOrder: true );

        // The closure: the result of a command is in its frontier.
        report = Analyze( $$"""{ "Types": [ "{{NS}}.IGetDataCommand, {{Asm}}" ] }""" );
        report.Previews.Select( p => p.Group ).Distinct().ShouldBe( [CrisFrontierAnalyzer.CommandsPreview, CrisFrontierAnalyzer.TypesPreview] );
        Commands( report ).ShouldBe( [$"{NS}.IGetDataCommand"] );
    }

    [Test]
    public void the_preview_of_all_the_types_has_the_closure_and_the_kinds()
    {
        var report = Analyze( $$"""{ "Types": [ "{{NS}}.IGetDataCommand, {{Asm}}" ] }""" );
        var types = report.Previews.Where( p => p.Group == CrisFrontierAnalyzer.TypesPreview ).ToList();
        types.Single( p => p.Text == $"{NS}.IGetDataCommand" ).Detail.ShouldBe( "Command" );
        types.ShouldContain( p => p.Detail == "PrimaryPoco" );
        types.ShouldContain( p => p.Text == "string" && p.Detail == "Basic" );
        types.ShouldNotContain( p => p.Text == $"{NS}.IPingCommand" );
        types.Select( p => p.Text ).ShouldBeInOrder( SortDirection.Ascending, System.StringComparer.Ordinal );
        // No protocol: the frontier is not the one of a client.
        types.ShouldAllBe( p => !p.Detail!.Contains( "protocol" ) );
    }

    [Test]
    public void every_entry_is_checked_on_its_path()
    {
        var report = Analyze( $$"""
            {
              "Types": [
                "Nope",
                "Some.IUnknown, Nowhere",
                "{{NS}}.ISecretCommand, {{Asm}}",
                "*, Nowhere",
                "{{NS}}.IAdminCommand, {{Asm}}"
              ]
            }
            """ );
        report.HasError.ShouldBeTrue();
        Commands( report ).ShouldBeEmpty();
        report.Entries.Select( e => (e.Path, e.State) ).ShouldBe( [
            ("Apps:$App:F:Types:0", CKonfEntryState.Unknown),
            ("Apps:$App:F:Types:1", CKonfEntryState.Unknown),
            ("Apps:$App:F:Types:2", CKonfEntryState.Refused),
            ("Apps:$App:F:Types:3", CKonfEntryState.Known),
            ("Apps:$App:F:Types:4", CKonfEntryState.Known) ], ignoreOrder: true );
        report.Problems.Select( p => (p.Path, p.Level, p.Fix) ).ShouldBe( [
            ("Apps:$App:F:Types:0", LogLevel.Error, CKonfReport.RemoveEntryFix),
            ("Apps:$App:F:Types:1", LogLevel.Error, CKonfReport.RemoveEntryFix),
            ("Apps:$App:F:Types:2", LogLevel.Error, null),
            ("Apps:$App:F:Types:3", LogLevel.Warn, null) ], ignoreOrder: true );
        report.Problems.Single( p => p.Path.EndsWith( ":0" ) ).Message.ShouldStartWith( "'Nope' is an unknown frontier." );
        report.Problems.Single( p => p.Path.EndsWith( ":1" ) ).Message.ShouldBe( "'Some.IUnknown, Nowhere' is not a Poco type of the App." );
        report.Problems.Single( p => p.Path.EndsWith( ":2" ) ).Message.ShouldContain( "is [Private]: it never travels." );
        // A problem is on its entry: its message doesn't repeat the path of the frontier.
        report.Problems.ShouldAllBe( p => !p.Message.Contains( "Apps:$App:F" ) );
    }

    [Test]
    public void an_invalid_entry_or_value_is_reported()
    {
        var report = Analyze( """{ "Types": [ "A B", "" ] }""" );
        report.Problems.Select( p => (p.Path, p.Fix) ).ShouldBe( [("Apps:$App:F:Types:0", null), ("Apps:$App:F:Types:1", CKonfReport.RemoveEntryFix)], ignoreOrder: true );
        report.Entries.ShouldAllBe( e => e.State == CKonfEntryState.Refused );

        report = Analyze( """{ "ExcludedTypes": [ "None" ] }""" );
        report.Problems.Single().ShouldSatisfyAllConditions( p => p.Path.ShouldBe( "Apps:$App:F" ),
                                                             p => p.Message.ShouldContain( "has no \"Types\"" ) );
    }

    static ImmutableConfigurationSection Section( string path, string json )
    {
        var m = new MutableConfigurationSection( path );
        m.AddJson( json );
        return new ImmutableConfigurationSection( m );
    }
}
