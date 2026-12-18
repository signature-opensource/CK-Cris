using CK.Core;
using CK.Cris.AmbientValues;
using CK.Testing;
using NUnit.Framework;
using System;
using System.Threading.Tasks;
using static CK.Testing.MonitorTestHelper;

#pragma warning disable CS1591 // Missing XML comment for publicly visible type or member

namespace CK.Cris.Tests;

[TestFixture]
public partial class AmbientValuesTests
{
    public partial interface IInvalid1Command : ICommand
    {
        [AmbientServiceValue]
        int NoWay { get; set; }
    }

    public partial interface IInvalid2Command : ICommand
    {
        [AmbientServiceValue]
        string NoWay { get; set; }
    }

    [TestCase( typeof( IInvalid1Command ), "int" )]
    [TestCase( typeof( IInvalid2Command ), "string" )]
    public async Task AmbientValues_must_be_nullable_Async( Type t, string badType )
    {
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( CrisDirectory ), t );
        await configuration.GetFailedAutomaticServicesAsync(
            $"[AmbientServiceValue] '{badType} CK.Cris.Tests.AmbientValuesTests.{t.Name}.NoWay' must be nullable. Ambient values must always be nullable." );
    }

    public partial interface IInvalid1Values : IAmbientValues
    {
        int? NoWay { get; set; }
    }

    public partial interface IInvalid2Values : IAmbientValues
    {
        string? NoWay { get; set; }
    }

    [TestCase( typeof( IInvalid1Values ), "int" )]
    [TestCase( typeof( IInvalid2Values ), "string" )]
    public async Task IAmbientValues_properties_must_not_be_nullable_Async( Type t, string badType )
    {
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( CrisDirectory ), t );
        await configuration.GetFailedAutomaticServicesAsync( $"IAmbientValues properties cannot be nullable: {badType}? NoWay." );
    }

    public partial interface IAmNotCrisPoco : IPoco
    {
        [AmbientServiceValue]
        string? NoWay { get; set; }
    }

    [Test]
    public async Task AmbientValues_properties_can_only_appear_in_Cris_Poco_Types_Async()
    {
        // Add the IAmbientValuesCollectCommand so that there is at least one Poco otherwise
        // Poco handling is skipped.
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( CrisDirectory ), typeof( IAmNotCrisPoco ), typeof( IAmbientValuesCollectCommand ) );
        await configuration.GetFailedAutomaticServicesAsync(
            "Invalid [AmbientServiceValue] 'CK.Cris.Tests.AmbientValuesTests.IAmNotCrisPoco.NoWay' on PrimaryPoco. Only ICrisPoco properties can be AmbientService values." );
    }

    public partial interface IAmCommand : ICommand
    {
        [AmbientServiceValue]
        string? V1 { get; set; }
    }

    public partial interface IAmEvent : IEvent
    {
        [AmbientServiceValue]
        int? V2 { get; set; }
    }

    public partial interface ITestAmbientValues : IAmbientValues
    {
        string V1 { get; set; }
        int V2 { get; set; }
    }

    [Test]
    public async Task AmbientValues_properties_must_match_IAmbiantValues_properties_Types_Async()
    {
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( CrisDirectory ),
                                              typeof( IAmCommand ),
                                              typeof( IAmEvent ),
                                              typeof( ITestAmbientValues ),
                                              typeof( IAmbientValuesCollectCommand ) );
        // no error: V1 is a string and V2 is an int.
        await using var auto = (await configuration.RunSuccessfullyAsync()).CreateAutomaticServices();
    }


    public sealed class MissingAmbientServiceHub : ISingletonAutoService
    {
        [RestoreAmbientServices]
        public void ConfigureCurrentCulture( IAmCommand cmd )
        {
        }
    }

    [Test]
    public async Task missing_AmbientServiceHub_in_RestoreAmbientServices_Async()
    {
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( CrisDirectory ),
                                              typeof( IAmCommand ),
                                              typeof( MissingAmbientServiceHub ),
                                              typeof( ITestAmbientValues ) );
        await configuration.GetFailedAutomaticServicesAsync(
            "[RestoreAmbientServices] method 'MissingAmbientServiceHub.ConfigureCurrentCulture( IAmCommand cmd )' must take a 'AmbientServiceHub' parameter to configure the ambient services." );
    }

}

