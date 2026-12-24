using CK.Core;
using CK.Setup;
using CK.Testing;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Shouldly;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using static CK.Testing.MonitorTestHelper;

#pragma warning disable CS1591 // Missing XML comment for publicly visible type or member

namespace CK.Cris.Tests;


[TestFixture]
public partial class CrisDirectoryTests
{
    [ExternalName( "Test", "PreviousTest1", "PreviousTest2" )]
    public partial interface ITestCommand : ICommand
    {
    }

    [Test]
    public async Task simple_command_models_Async()
    {
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( CrisDirectory ), typeof( ITestCommand ) );
        await using var auto = (await configuration.RunSuccessfullyAsync()).CreateAutomaticServices();

        var poco = auto.Services.GetRequiredService<PocoDirectory>();

        var d = auto.Services.GetRequiredService<CrisDirectory>();
        d.CrisPocoModels.Count.ShouldBe( 1 );
        var m = d.CrisPocoModels[0];
        m.Handlers.ShouldBeEmpty();
        m.CrisPocoIndex.ShouldBe( 0 );
        m.PocoName.ShouldBe( "Test" );
        m.PreviousNames.ShouldBe( ["PreviousTest1", "PreviousTest2"], ignoreOrder: true );
        m.ShouldBeSameAs( poco.Find( "PreviousTest1" ) ).ShouldBeSameAs( poco.Find( "PreviousTest2" ) );
        var cmd = m.Create();
        cmd.CrisPocoModel.ShouldBeSameAs( m );
    }

    public partial interface ITestEvent : IEvent
    {
    }

    [Test]
    public async Task read_only_commands_and_events_expose_their_model_Async()
    {
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( CrisDirectory ), typeof( ITestCommand ), typeof( ITestEvent ) );
        await using var auto = (await configuration.RunSuccessfullyAsync()).CreateAutomaticServices();

        var poco = auto.Services.GetRequiredService<PocoDirectory>();
        var cmd = poco.Create<ITestCommand>();
        IImmutableTestCommand roCmd = cmd.ToImmutable();
        roCmd.CrisPocoModel.ShouldBeSameAs( cmd.CrisPocoModel );
        ((IImmutableCrisPoco)roCmd).CrisPocoModel.ShouldBeSameAs( cmd.CrisPocoModel );

        var evt = poco.Create<ITestEvent>();
        IImmutableTestEvent roEvt = evt.ToImmutable();
        roEvt.CrisPocoModel.ShouldBeSameAs( evt.CrisPocoModel );
    }

    public partial interface ITestSpecCommand : ITestCommand, IEvent
    {
    }

    [Test]
    public async Task IEvent_cannot_be_a_ICommand_Async()
    {
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            var configuration = TestHelper.CreateDefaultEngineConfiguration();
            configuration.FirstBinPath.Types.Add( typeof( CrisDirectory ), typeof( ITestSpecCommand ) );
            await configuration.GetFailedAutomaticServicesAsync(
                "Cris '[PrimaryPoco]CK.Cris.Tests.CrisDirectoryTests.ITestCommand' cannot be both a IEvent and a IAbstractCommand." );
        }
    }

    public partial interface ICmdNoWay : IEvent, ICommand<int>
    {
    }

    public class RealObjectHandler : IRealObject
    {
        [CommandHandler]
        public void Handle( ITestCommand command ) { }
    }

    public class AnotherRealObject : IRealObject
    {
    }

    [Test]
    public async Task the_handlers_of_a_real_object_are_ignored_in_the_purely_unified_App_Async()
    {
        // No BinPath holds all the real objects: the purely unified App holds the real objects of both, not the
        // CrisDirectory (a singleton): it has no Cris directory, its handlers register nothing.
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( CrisDirectory ), typeof( ITestCommand ), typeof( RealObjectHandler ) );
        var second = new BinPathConfiguration
        {
            Name = "Second",
            Path = configuration.FirstBinPath.Path,
            ProjectPath = configuration.FirstBinPath.ProjectPath,
            CompileOption = CompileOption.None,
            GenerateSourceFiles = false
        };
        second.Types.Add( typeof( AnotherRealObject ) );
        configuration.AddBinPath( second );
        await using var auto = (await configuration.RunSuccessfullyAsync()).CreateAutomaticServices();
        var d = auto.Services.GetRequiredService<CrisDirectory>();
        d.CrisPocoModels.Count.ShouldBe( 1 );
        d.CrisPocoModels[0].Handlers.Length.ShouldBe( 1 );
    }

    [Test]
    public async Task a_handler_brings_the_CrisDirectory_Async()
    {
        // The App lists single types: the handler of RealObjectHandler brings the CrisDirectory ([AlsoRegisterType] of
        // its attribute class).
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( ITestCommand ), typeof( RealObjectHandler ) );
        await using var auto = (await configuration.RunSuccessfullyAsync()).CreateAutomaticServices();
        var d = auto.Services.GetRequiredService<CrisDirectory>();
        d.CrisPocoModels.ShouldHaveSingleItem().Handlers.Length.ShouldBe( 1 );
    }

    [Test]
    public async Task excluding_the_CrisDirectory_of_an_App_with_a_handler_is_an_error_Async()
    {
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( ITestCommand ), typeof( RealObjectHandler ) );
        configuration.FirstBinPath.ExcludedTypes.Add( typeof( CrisDirectory ) );
        await configuration.GetFailedAutomaticServicesAsync( "but 'CK.Cris.Tests.CrisDirectoryTests.RealObjectHandler' requires it (" );
    }

    [Internal]
    public partial interface INotHandledCommand : ICommand<int>
    {
    }

    public partial interface IPartyTestCommand : ICommand, ICommandTargetParty
    {
    }

    public partial interface IEndpointTestCommand : ICommand, ICommandEndpointOnly
    {
    }

    [Test]
    public async Task the_commands_and_their_handlers_are_described_Async()
    {
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( CrisDirectory ), typeof( ITestCommand ), typeof( INotHandledCommand ), typeof( RealObjectHandler ),
                                              typeof( IPartyTestCommand ), typeof( IEndpointTestCommand ) );
        var result = await configuration.RunSuccessfullyAsync();
        var section = result.FirstBinPath.Description.Find( "Cris" ).ShouldNotBeNull();
        section.Title.ShouldBe( "The Cris commands" );
        var commands = section.Content["Commands"]!.AsArray();
        commands.Select( c => (string?)c!["Name"] ).ShouldBe( ["CK.Cris.Tests.CrisDirectoryTests.IEndpointTestCommand",
                                                               "CK.Cris.Tests.CrisDirectoryTests.INotHandledCommand",
                                                               "CK.Cris.Tests.CrisDirectoryTests.IPartyTestCommand",
                                                               "Test"] );
        // The target of a command: absent for a singleton command.
        commands.Select( c => (string?)c!["Target"] ).ShouldBe( ["EndpointOnly", null, "Party", null] );
        var notHandled = commands[1]!;
        notHandled["Kind"]!.GetValue<string>().ShouldBe( "CommandWithResult" );
        notHandled["Exposure"]!.GetValue<string>().ShouldBe( "Internal" );
        notHandled["Result"]!.GetValue<string>().ShouldBe( "int" );
        notHandled["Handler"].ShouldBeNull();
        var handled = commands[3]!;
        handled["Exposure"]!.GetValue<string>().ShouldBe( "Public" );
        handled["Sensitive"]!.GetValue<bool>().ShouldBeFalse();
        handled["Handler"]!["Type"]!.GetValue<string>().ShouldBe( "CK.Cris.Tests.CrisDirectoryTests.RealObjectHandler" );
        handled["Handler"]!["Method"]!.GetValue<string>().ShouldBe( "Handle" );
        handled["Handler"]!["Assembly"]!.GetValue<string>().ShouldBe( "CK.Cris.Tests" );
        handled["Handler"]!["Parameter"]!.GetValue<string>().ShouldBe( "CK.Cris.Tests.CrisDirectoryTests.ITestCommand" );
        handled["IncomingValidators"]!.AsArray().ShouldBeEmpty();
        section.Content["Events"]!.AsArray().ShouldBeEmpty();
        section.Markdown.ShouldContain( "| `Test` | Public | `CK.Cris.Tests.CrisDirectoryTests.RealObjectHandler.Handle` |" );
        section.Markdown.ShouldContain( "| `CK.Cris.Tests.CrisDirectoryTests.INotHandledCommand` | Internal | *not handled* |" );
    }

    [Test]
    public async Task IEvent_cannot_be_a_ICommand_TResult_Async()
    {
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            var configuration = TestHelper.CreateDefaultEngineConfiguration();
            configuration.FirstBinPath.Types.Add( typeof( CrisDirectory ), typeof( ICmdNoWay ) );
            await configuration.GetFailedAutomaticServicesAsync(
                "Cris '[PrimaryPoco]CK.Cris.Tests.CrisDirectoryTests.ICmdNoWay' cannot be both a IEvent and a IAbstractCommand." );
        }
    }

}

