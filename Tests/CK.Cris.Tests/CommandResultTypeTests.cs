using CK.Core;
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
public partial class CommandResultTypeTests
{
    public partial interface IIntCommand : ICommand<int>
    {
    }

    public class IntCommandHandler : IAutoService
    {
        [CommandHandler]
        public int HandleIntCommand( IIntCommand cmd ) => 3712;
    }


    [Test]
    public async Task simple_basic_return_Async()
    {
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( CrisDirectory ), typeof( IIntCommand ), typeof( IntCommandHandler ) );
        await using var auto = (await configuration.RunSuccessfullyAsync()).CreateAutomaticServices();

        var d = auto.Services.GetRequiredService<CrisDirectory>();
        d.CrisPocoModels[0].ResultType.ShouldBe( typeof( int ) );
        d.CrisPocoModels[0].IsHandled.ShouldBeTrue();
        d.CrisPocoModels[0].Handlers[0].MethodName.ShouldBe( "HandleIntCommand" );
    }

    public partial interface IIntButObjectCommand : IIntCommand, ICommand<object>
    {
    }

    [Test]
    public async Task a_specialized_command_can_generalize_the_initial_result_type_Async()
    {
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( CrisDirectory ), typeof( IIntButObjectCommand ) );
        await using var auto = (await configuration.RunSuccessfullyAsync()).CreateAutomaticServices();
        var d = auto.Services.GetRequiredService<CrisDirectory>();
        var cmdModel = d.CrisPocoModels[0];
        cmdModel.CommandType.IsAssignableTo( typeof( IIntButObjectCommand ) ).ShouldBeTrue();
        cmdModel.ResultType.ShouldBe( typeof( int ) );
    }

    public partial interface IIntButStringCommand : IIntCommand, ICommand<string>
    {
    }

    [Test]
    public async Task incompatible_result_type_Async()
    {
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( CrisDirectory ), typeof( IIntButStringCommand ) );
        await configuration.GetFailedAutomaticServicesAsync(
            """
            Command '[PrimaryPoco]CK.Cris.Tests.CommandResultTypeTests.IIntCommand' declares incompatible results '[AbstractPoco]CK.Cris.ICommand<int>' ,'[AbstractPoco]CK.Cris.ICommand<string>'.
            Result types are incompatible and cannot be reduced.
            """ );
    }

    [Test]
    public async Task when_IPoco_result_are_not_closed_this_is_invalid_Async()
    {
        {
            var configuration = TestHelper.CreateDefaultEngineConfiguration();
            configuration.FirstBinPath.Types.Add( typeof( CrisDirectory ), typeof( IWithMorePocoResultCommand ), typeof( IMoreResult ) );
            await using var auto = (await configuration.RunSuccessfullyAsync()).CreateAutomaticServices();
            var d = auto.Services.GetRequiredService<CrisDirectory>();
            var cmdModel = d.CrisPocoModels[0];
            cmdModel.CommandType.IsAssignableTo( typeof( IWithMorePocoResultCommand ) ).ShouldBeTrue();
            cmdModel.ResultType.IsAssignableTo( typeof( IMoreResult ) ).ShouldBeTrue();
        }
        {
            var configuration = TestHelper.CreateDefaultEngineConfiguration();
            configuration.FirstBinPath.Types.Add( typeof( CrisDirectory ), typeof( IWithAnotherPocoResultCommand ), typeof( IAnotherResult ) );
            await using var auto = (await configuration.RunSuccessfullyAsync()).CreateAutomaticServices();
            var d = auto.Services.GetRequiredService<CrisDirectory>();
            var cmdModel = d.CrisPocoModels[0];
            cmdModel.CommandType.IsAssignableTo( typeof( IWithAnotherPocoResultCommand ) ).ShouldBeTrue();
            cmdModel.ResultType.IsAssignableTo( typeof( IAnotherResult ) ).ShouldBeTrue();
        }
        {
            var configuration = TestHelper.CreateDefaultEngineConfiguration();
            configuration.FirstBinPath.Types.Add( typeof( CrisDirectory ), typeof( IUnifiedButNotTheResultCommand ), typeof( IMoreResult ), typeof( IAnotherResult ) );
            await configuration.GetFailedAutomaticServicesAsync(
                """
                Command '[PrimaryPoco]CK.Cris.Tests.IWithPocoResultCommand' declares incompatible results '[AbstractPoco]CK.Cris.ICommand<CK.Cris.Tests.IMoreResult>' ,'[AbstractPoco]CK.Cris.ICommand<CK.Cris.Tests.IAnotherResult>'.
                Result types are incompatible and cannot be reduced.
                """ );
        }
        {
            var configuration = TestHelper.CreateDefaultEngineConfiguration();
            configuration.FirstBinPath.Types.Add( typeof( CrisDirectory ), typeof( IWithTheResultUnifiedCommand ), typeof( IUnifiedResult ) );
            await using var auto = (await configuration.RunSuccessfullyAsync()).CreateAutomaticServices();
            var d = auto.Services.GetRequiredService<CrisDirectory>();
            var cmdModel = d.CrisPocoModels[0];
            cmdModel.CommandType.IsAssignableTo( typeof( IWithTheResultUnifiedCommand ) ).ShouldBeTrue();
            cmdModel.ResultType.IsAssignableTo( typeof( IUnifiedResult ) ).ShouldBeTrue();
        }
    }

    public partial interface IMultiCommandsCommand : ICommand<IList<IIntCommand>>
    {
    }

    public class CommandOfCommandsHandler : IAutoService
    {
        [CommandHandler]
        public IList<IIntCommand> CreateMultipleCommand( IMultiCommandsCommand cmd ) => [];
    }

    [Test]
    public async Task command_return_List_of_Ref_Type_Async()
    {
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( CrisDirectory ),
                                                typeof( IMultiCommandsCommand ),
                                                typeof( IIntCommand ),
                                                typeof( CommandOfCommandsHandler ) );
        await using var auto = (await configuration.RunSuccessfullyAsync()).CreateAutomaticServices();

        var directory = auto.Services.GetRequiredService<CrisDirectory>();
        directory.CrisPocoModels.Count.ShouldBe( 2 );
        directory.CrisPocoModels.Single( m => m.CommandType.Name == "CommandResultTypeTests_IIntCommand_CK" ).IsHandled.ShouldBeFalse( "IIntCommand is not handled." );
        var multi = directory.CrisPocoModels.Single( m => m.CommandType.Name == "CommandResultTypeTests_IMultiCommandsCommand_CK" );
        multi.IsHandled.ShouldBeTrue();
        multi.Handlers.Length.ShouldBe( 1 );
        multi.Handlers[0].MethodName.ShouldBe( "CreateMultipleCommand" );
    }

    // To be investigated.
    //[Test]
    //public async Task command_with_unregistered_returned_Types_is_an_error_Async()
    //{
    //    // We don't register IIntCommand here.
    //    var configuration = TestHelper.CreateDefaultEngineConfiguration();
    //    configuration.FirstBinPath.Types.Add( typeof( CrisDirectory ),
    //                                            typeof( IMultiCommandsCommand ),
    //                                            typeof( CommandOfCommandsHandler ) );
    //    await configuration.GetFailedAutomaticServicesAsync(
    //        """
    //        Command '[PrimaryPoco]CK.Cris.Tests.CommandResultTypeTests.IMultiCommandsCommand' has at least one unregistered type:
    //        [List]IList<CK.Cris.Tests.CommandResultTypeTests.IIntCommand>.
    //        """ );
    //}

    public partial interface IStringCommand : ICommand<string> { }

    public class NullableStringHandler : IAutoService
    {
        [CommandHandler]
        public string? Handle( IStringCommand cmd ) => null;
    }

    [Test]
    public async Task a_nullable_handler_result_for_a_non_nullable_declared_result_is_an_error_Async()
    {
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( CrisDirectory ), typeof( IStringCommand ), typeof( NullableStringHandler ) );
        await configuration.GetFailedAutomaticServicesAsync(
            "Handler method 'NullableStringHandler.Handle( IStringCommand cmd )' returns a nullable result but command 'CK.Cris.Tests.CommandResultTypeTests.IStringCommand' declares the non nullable result 'string'." );
    }

    public class NullableStringAsyncHandler : IAutoService
    {
        [CommandHandler]
        public Task<string?> HandleAsync( IStringCommand cmd ) => Task.FromResult<string?>( null );
    }

    [Test]
    public async Task the_same_check_looks_through_the_task_Async()
    {
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( CrisDirectory ), typeof( IStringCommand ), typeof( NullableStringAsyncHandler ) );
        await configuration.GetFailedAutomaticServicesAsync(
            "Handler method 'NullableStringAsyncHandler.HandleAsync( IStringCommand cmd )' returns a nullable result but command 'CK.Cris.Tests.CommandResultTypeTests.IStringCommand' declares the non nullable result 'string'." );
    }

    public partial interface INullableStringCommand : ICommand<string?> { }

    public class NotNullStringHandler : IAutoService
    {
        [CommandHandler]
        public string Handle( INullableStringCommand cmd ) => "A";
    }

    [Test]
    public async Task a_non_nullable_handler_result_for_a_nullable_declared_result_is_accepted_Async()
    {
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( CrisDirectory ), typeof( INullableStringCommand ), typeof( NotNullStringHandler ) );
        await using var auto = (await configuration.RunSuccessfullyAsync()).CreateAutomaticServices();
        var d = auto.Services.GetRequiredService<CrisDirectory>();
        d.CrisPocoModels.Single( m => m.CommandType.IsAssignableTo( typeof( INullableStringCommand ) ) ).IsHandled.ShouldBeTrue();
    }

    public partial interface ITupleCommand : ICommand<(int A, string B)> { }

    public class OtherNamesTupleHandler : IAutoService
    {
        [CommandHandler]
        public ValueTask<(int X, string Y)> HandleAsync( ITupleCommand cmd ) => ValueTask.FromResult( (1, "A") );
    }

    [Test]
    public async Task tuple_names_must_match_the_declared_names_Async()
    {
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( CrisDirectory ), typeof( ITupleCommand ), typeof( OtherNamesTupleHandler ) );
        await configuration.GetFailedAutomaticServicesAsync(
            "Handler method 'OtherNamesTupleHandler.HandleAsync( ITupleCommand cmd )' returns a value tuple named '(X, Y)' but command 'CK.Cris.Tests.CommandResultTypeTests.ITupleCommand' declares '(A, B)'." );
    }

    public class UnnamedTupleHandler : IAutoService
    {
        [CommandHandler]
        public (int, string) Handle( ITupleCommand cmd ) => (1, "A");
    }

    [Test]
    public async Task a_handler_tuple_without_names_is_accepted_Async()
    {
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( CrisDirectory ), typeof( ITupleCommand ), typeof( UnnamedTupleHandler ) );
        await using var auto = (await configuration.RunSuccessfullyAsync()).CreateAutomaticServices();
        var d = auto.Services.GetRequiredService<CrisDirectory>();
        d.CrisPocoModels.Single( m => m.CommandType.IsAssignableTo( typeof( ITupleCommand ) ) ).IsHandled.ShouldBeTrue();
    }
}
