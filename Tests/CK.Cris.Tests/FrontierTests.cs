using CK.Core;
using CK.Engine.ReaDI;
using CK.Setup;
using CK.Setup.Cris;
using CK.Testing;
using CK.TypeCache;
using NUnit.Framework;
using Shouldly;
using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using static CK.Testing.MonitorTestHelper;

#pragma warning disable CS1591 // Missing XML comment for publicly visible type or member

namespace CK.Cris.Tests;

public partial interface IFrontierData : IPoco
{
    string Name { get; set; }
}

public partial interface IFrontierPublicCommand : ICommand
{
    IFrontierData? Data { get; set; }
}

[Internal]
public partial interface IFrontierInternalCommand : ICommand
{
}

[Private]
public partial interface IFrontierPrivateCommand : ICommand
{
}

[AttributeUsage( AttributeTargets.Class )]
public sealed class CompileFrontiersAttribute : EngineAttribute
{
    public CompileFrontiersAttribute()
        : base( "CK.Cris.Tests.CompileFrontiersAttributeImpl, CK.Cris.Tests" )
    {
    }
}

/// <summary>
/// Compiles frontiers with the compiler of the App and keeps the type sets (the types of their non nullable types).
/// </summary>
[ReaDI]
public sealed class CompileFrontiersAttributeImpl : EngineAttributeImpl<ICachedType, CompileFrontiersAttribute>
{
    public static Type[]? Glob;
    public static Type[]? AllButInternal;
    public static Type[]? Data;
    public static Type[]? Inline;
    public static string[]? PrivateErrors;
    public static bool NoneIsEmpty;

    [ReaDI]
    public void Compile( IActivityMonitor monitor, AppGenContext app, CrisFrontierCompiler compiler )
    {
        Glob = Types( compiler.TryCompile( monitor, "Glob" ) );
        AllButInternal = Types( compiler.TryCompile( monitor, "AllButInternal" ) );
        Data = Types( compiler.TryCompile( monitor, "data" ) );
        NoneIsEmpty = compiler.TryCompile( monitor, "None" ).ShouldNotBeNull().NonNullableTypes.Count == 0;
        var inline = FrontierTests.Value( "Remotes:X:Frontier", """{ "Types": [ "Data", "CK.Cris.Tests.IFrontierInternalCommand, CK.Cris.Tests" ] }""" );
        Inline = Types( compiler.TryCompile( monitor, CrisFrontier.TryRead( monitor, inline ).ShouldNotBeNull() ) );
        // A private command never travels: an error (on another monitor, the run must succeed).
        var other = new ActivityMonitor( ActivityMonitorOptions.SkipAutoConfiguration );
        using( other.CollectTexts( out var texts ) )
        {
            var f = CrisFrontier.TryRead( other, FrontierTests.Value( "R:Frontier", """{ "Types": "CK.Cris.Tests.IFrontierPrivateCommand, CK.Cris.Tests" }""" ) );
            compiler.TryCompile( other, f.ShouldNotBeNull() ).ShouldBeNull();
            PrivateErrors = texts.ToArray();
        }
    }

    static Type[]? Types( IPocoTypeSet? set ) => set?.NonNullableTypes.Where( t => t is IPrimaryPocoType ).Select( t => t.Type ).ToArray();
}

[CompileFrontiers]
public sealed class WithFrontiers : IRealObject { }

[TestFixture]
public class FrontierTests
{
    // The section of a JSON value (a string, an array or an object) at a path.
    internal static ImmutableConfigurationSection Value( string path, string json )
    {
        int i = path.LastIndexOf( ':' );
        int j = path.LastIndexOf( ':', i - 1 );
        var key = path[(j + 1)..i];
        return ImmutableConfigurationSection.CreateFromJson( j < 0 ? "" : path[..j], key, $$"""{ "{{path[(i + 1)..]}}": {{json}} }""" ).GetSection( path[(i + 1)..] );
    }

    static CrisFrontier? Parse( string json, out string[] errors )
    {
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            var f = CrisFrontier.TryRead( TestHelper.Monitor, Value( "Remotes:X:Frontier", json ) );
            errors = texts.ToArray();
            return f;
        }
    }

    [Test]
    public void a_frontier_is_an_object_with_Types_and_ExcludedTypes()
    {
        var f = Parse( """{ "Types": [ "Public" ] }""", out _ ).ShouldNotBeNull();
        f.Name.ShouldBe( "Public" );
        f.Path.ShouldBe( "Remotes:X:Frontier" );
        f.ToString().ShouldBe( """{ "Types": [ "Public" ] }""" );

        // A string is one entry: a glob or a type name is never split on its comma.
        f = Parse( """{ "Types": "*, CK.IO.UserManagement" }""", out _ ).ShouldNotBeNull();
        f.Types.ShouldHaveSingleItem().Kind.ShouldBe( CrisFrontierEntryKind.Glob );
        f.Types[0].AssemblyName.ShouldBe( "CK.IO.UserManagement" );

        f = Parse( """{ "Types": [ "*, CK.IO.UserManagement", "CK.IO.ICreateUserCommand, CK.IO.User, Version=1.0.0.0", "Public" ] }""", out _ ).ShouldNotBeNull();
        f.Name.ShouldBeNull();
        f.Types.Select( e => e.Kind ).ShouldBe( [CrisFrontierEntryKind.Glob, CrisFrontierEntryKind.Type, CrisFrontierEntryKind.Name] );
        f.Types[0].AssemblyName.ShouldBe( "CK.IO.UserManagement" );
        f.Types[1].TypeName.ShouldBe( "CK.IO.ICreateUserCommand" );
        f.Types[1].AssemblyName.ShouldBe( "CK.IO.User" );
        f.ReferencedNames.ShouldBe( ["Public"] );

        f = Parse( """{ "Types": "AllExchangeable", "ExcludedTypes": [ "*, CK.IO.AppIdentity.Enlistment" ] }""", out _ ).ShouldNotBeNull();
        f.Types.ShouldHaveSingleItem().Text.ShouldBe( "AllExchangeable" );
        f.ExcludedTypes.ShouldHaveSingleItem().Kind.ShouldBe( CrisFrontierEntryKind.Glob );
        f.Name.ShouldBeNull( "Not a single name: it has exclusions." );
        f.ToString().ShouldBe( """{ "Types": [ "AllExchangeable" ], "ExcludedTypes": [ "*, CK.IO.AppIdentity.Enlistment" ] }""" );

        // A string or a list is not a frontier.
        Parse( "\"Public\"", out var errors ).ShouldBeNull();
        errors.ShouldContain( e => e.Contains( "'Remotes:X:Frontier' must be an object" ) );
        Parse( """[ "Public" ]""", out errors ).ShouldBeNull();
        errors.ShouldContain( e => e.Contains( "'Remotes:X:Frontier' must be an object" ) );

        Parse( """{ "Nope": "A" }""", out errors ).ShouldBeNull();
        errors.ShouldContain( e => e.Contains( "Unknown key 'Remotes:X:Frontier:Nope'" ) );
        Parse( """{ "ExcludedTypes": "A" }""", out errors ).ShouldBeNull();
        errors.ShouldContain( e => e.Contains( "has no \"Types\"" ) );
        Parse( """{}""", out errors ).ShouldBeNull();
        errors.ShouldContain( e => e.Contains( "has no \"Types\"" ) );
        Parse( """{ "Types": [ " " ] }""", out errors ).ShouldBeNull();
        errors.ShouldContain( e => e.Contains( "\"None\" lets nothing through" ) );
        Parse( """{ "Types": "A B" }""", out errors ).ShouldBeNull();
        errors.ShouldContain( e => e.Contains( "'A B' is not a valid name" ) );
        Parse( """{ "Types": [ "CK.IO.*, CK.IO" ] }""", out errors ).ShouldBeNull();
        errors.ShouldContain( e => e.Contains( "the only glob is \"*, Assembly\"" ) );
    }

    static CrisFrontiers? Read( string json, out string[] errors )
    {
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            var collector = new UserMessageCollector( new CurrentCultureInfo( new TranslationService(), NormalizedCultureInfo.CodeDefault ) );
            ConfigurationModelReader.TryRead<CrisConfiguration>( Value( "App:Cris", $$"""{ "Frontiers": {{json}} }""" ), "App:Cris", collector, out var cris )
                                    .ShouldBeTrue();
            var f = CrisFrontiers.TryRead( TestHelper.Monitor, "App:Cris:Frontiers", cris!.Frontiers );
            errors = texts.ToArray();
            return f;
        }
    }

    [Test]
    public void the_named_frontiers_reference_known_names_without_cycle()
    {
        var f = Read( """{ "Admin": { "Types": [ "Public", "*, CK.IO.UserManagement" ] }, "Public": { "Types": "AllExchangeable", "ExcludedTypes": "None" } }""", out _ ).ShouldNotBeNull();
        f.Named.Keys.ShouldBe( ["Admin", "Public"], ignoreOrder: true );
        f.GetFilterName( "admin" ).ShouldBe( "Frontier:Admin" );
        f.GetFilterName( "allexchangeable" ).ShouldBe( "AllExchangeable" );
        f.GetFilterName( "None" ).ShouldBe( "None" );
        f.Named["Admin"].Path.ShouldBe( "App:Cris:Frontiers:Admin" );
        CrisFrontiers.TryRead( TestHelper.Monitor, "App:Cris:Frontiers", null ).ShouldBeSameAs( CrisFrontiers.Empty );

        Read( """{ "Admin": { "Types": [ "Nope" ] } }""", out var errors ).ShouldBeNull();
        errors.ShouldContain( e => e.Contains( "'App:Cris:Frontiers:Admin' references the unknown frontier 'Nope'" ) );
        Read( """{ "None": { "Types": "AllExchangeable" } }""", out errors ).ShouldBeNull();
        errors.ShouldContain( e => e.Contains( "are reserved names" ) );
        Read( """{ "A": { "Types": [ "B" ] }, "B": { "Types": "AllExchangeable", "ExcludedTypes": "C" }, "C": { "Types": "A" } }""", out errors ).ShouldBeNull();
        errors.ShouldContain( e => e.Contains( "The named frontiers reference themselves: A -> B -> C -> A." ) );
    }

    [Test]
    public async Task the_frontiers_are_compiled_with_the_types_of_the_App_Async()
    {
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( CrisDirectory ), typeof( CrisConfiguration ), typeof( WithFrontiers ),
                                              typeof( IFrontierData ), typeof( IFrontierPublicCommand ),
                                              typeof( IFrontierInternalCommand ), typeof( IFrontierPrivateCommand ) );
        configuration.EnsureAppContextConfiguration()["App"] = JsonNode.Parse( """
            {
              "Cris": {
                "Frontiers": {
                  "Glob": { "Types": "*, CK.Cris.Tests" },
                  "AllButInternal": { "Types": "AllExchangeable", "ExcludedTypes": "CK.Cris.Tests.IFrontierInternalCommand, CK.Cris.Tests" },
                  "Data": { "Types": [ "CK.Cris.Tests.IFrontierData, CK.Cris.Tests" ] }
                }
              }
            }
            """ );
        await configuration.RunSuccessfullyAsync();
        // A glob takes the public and internal commands and the Pocos of the assembly, never the private ones.
        CompileFrontiersAttributeImpl.Glob.ShouldBe( [typeof( IFrontierData ), typeof( IFrontierPublicCommand ), typeof( IFrontierInternalCommand )], ignoreOrder: true );
        // The exclusion wins.
        CompileFrontiersAttributeImpl.AllButInternal.ShouldNotBeNull().ShouldNotContain( typeof( IFrontierInternalCommand ) );
        CompileFrontiersAttributeImpl.AllButInternal.ShouldContain( typeof( IFrontierPublicCommand ) );
        // A type is itself and its closure (the closure of a command contains its fields).
        CompileFrontiersAttributeImpl.Data.ShouldBe( [typeof( IFrontierData )] );
        CompileFrontiersAttributeImpl.Inline.ShouldBe( [typeof( IFrontierData ), typeof( IFrontierInternalCommand )], ignoreOrder: true );
        CompileFrontiersAttributeImpl.NoneIsEmpty.ShouldBeTrue();
        CompileFrontiersAttributeImpl.PrivateErrors.ShouldNotBeNull().ShouldContain( e => e.Contains( "is [Private]: it never travels." ) );
    }
}
