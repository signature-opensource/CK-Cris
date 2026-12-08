using CK.Core;
using CK.Cris.AmbientValues;
using CK.Testing;
using Shouldly;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using static CK.Testing.MonitorTestHelper;

namespace CK.Cris.Executor.Tests;

[TestFixture]
public class CollectAmbientValuesTests
{
    /// <summary>
    /// Defines a set of ambient values that will be filled by the pseudo <see cref="AuthService"/> below.
    /// </summary>
    public interface IAuthAmbientValues : IAmbientValues
    {
        int ActorId { get; set; }
        int ActualActorId { get; set; }
        string DeviceId { get; set; }
    }

    /// <summary>
    /// Mimics the CK.Auth.CrisAuthenticationService of CK.Cris.Authentication (only the ambient values part, not the validation methods).
    /// </summary>
    public class AuthService : IAutoService
    {
        [CommandPostHandler]
        public void GetValues( IAmbientValuesCollectCommand cmd, AuthenticationInfo info, IAuthAmbientValues values )
        {
            values.ActorId = info.UnsafeActor.ActorId;
            values.ActualActorId = info.UnsafeActualActor.ActorId;
            values.DeviceId = info.DeviceId;
        }
    }

    /// <summary>
    /// Another example: exposes a set of roles.
    /// </summary>
    public interface ISecurityAmbientValues : IAmbientValues
    {
        string[] Roles { get; set; }
    }


    /// <summary>
    /// Mimics a service that will retrieve roles from a database for the current user (this uses an async handler).
    /// Here also, a real service should also validate one or more command part that corresponds to the ambient values.
    /// </summary>
    public class SecurityService : IAutoService
    {
        [CommandPostHandler]
        public async Task GetValuesAsync( IAmbientValuesCollectCommand cmd, IActivityMonitor monitor, AuthenticationInfo info, ISecurityAmbientValues values )
        {
            await Task.Delay( 25 );
            monitor.Info( $"User {info.UnsafeActor.ActorName} roles have been read from the database." );
            values.Roles = new[] { "Administrator", "Tester", "Approver" };
        }
    }

    [Test]
    public async Task CommandPostHandler_fills_the_resulting_ambient_values_Async()
    {
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( RawCrisExecutor ),
                                              typeof( IAmbientValuesCollectCommand ),
                                              typeof( AmbientValuesService ),
                                              typeof( AuthService ),
                                              typeof( AuthenticationInfo ),
                                              typeof( AuthenticationInfoDefaultProvider ),
                                              typeof( IAuthAmbientValues ),
                                              typeof( SecurityService ),
                                              typeof( ISecurityAmbientValues ) );

        var utcNow = DateTime.UtcNow;
        var authInfo = AuthenticationInfo.Create( new ActorInfo( 3712, "John", AuthLevel.Normal ), utcNow.AddDays( 1 ), null, "the-device", utcNow );

        await using var auto = (await configuration.RunSuccessfullyAsync()).CreateAutomaticServices( configureServices: services =>
        {
            services.AddScoped( s => authInfo );
            services.AddScoped<IActivityMonitor>( s => TestHelper.Monitor );
        } );

        using( var scope = auto.Services.CreateScope() )
        {
            var services = scope.ServiceProvider;
            var executor = services.GetRequiredService<RawCrisExecutor>();
            var cmd = services.GetRequiredService<IPocoFactory<IAmbientValuesCollectCommand>>().Create();

            var r = await executor.RawExecuteAsync( services, cmd );
            Throw.DebugAssert( r.Result != null );
            var auth = (IAuthAmbientValues)r.Result;
            auth.ActorId.ShouldBe( 3712 );
            auth.ActualActorId.ShouldBe( 3712 );
            auth.DeviceId.ShouldBe( authInfo.DeviceId );

            var sec = (ISecurityAmbientValues)r.Result;
            sec.Roles.ShouldBe( ["Administrator", "Tester", "Approver"], ignoreOrder: true );
        }
    }


    public interface ISomePart : ICrisPocoPart
    {
        [AmbientServiceValue]
        int? Something { get; set; }
    }

    public interface ISomeCommand : ICommand, ISomePart
    {
    }

    public class FakeHandlerButRequiredOtherwiseCommandIsSkipped
    {
        [CommandHandler]
        public void Handle( ISomeCommand command )
        {
        }
    }

    [Test]
    public async Task IAmbiantValues_must_cover_all_AmbientServiceValue_properties_Async()
    {
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( RawCrisExecutor ),
                                              typeof( IAmbientValuesCollectCommand ),
                                              typeof( AmbientValuesService ),
                                              typeof( ISomePart ),
                                              typeof( ISomeCommand ),
                                              typeof( FakeHandlerButRequiredOtherwiseCommandIsSkipped ) );
        await configuration.GetFailedAutomaticServicesAsync(
            "Missing IAmbientValues properties for [AmbientServiceValue] properties.",
            new[] { "'int Something { get; set; }'" } );
    }

    /// <summary>
    /// Ambient values that correspond to no [AmbientServiceValue] property: this is allowed.
    /// </summary>
    public interface IUnrelatedAmbientValues : IAmbientValues
    {
        string Unrelated { get; set; }
    }

    [Test]
    public async Task an_unrelated_IAmbiantValues_property_does_not_hide_a_missing_one_Async()
    {
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( RawCrisExecutor ),
                                              typeof( IAmbientValuesCollectCommand ),
                                              typeof( AmbientValuesService ),
                                              typeof( ISomePart ),
                                              typeof( ISomeCommand ),
                                              typeof( FakeHandlerButRequiredOtherwiseCommandIsSkipped ),
                                              typeof( IUnrelatedAmbientValues ) );
        await configuration.GetFailedAutomaticServicesAsync(
            "Missing IAmbientValues properties for [AmbientServiceValue] properties.",
            new[] { "'int Something { get; set; }'" } );
    }

    public interface ICultureCommand : ICommandCurrentCulture
    {
    }

    // Required to test ConfigureAmbientService since for a non handled commands
    // validators, configurators and post handlers are trimmed out.
    public sealed class FakeCommandHandler : IAutoService
    {
        [CommandHandler]
        public void Handle( ICultureCommand command ) { }
    }

    [Test]
    public async Task configuring_AmbientServiceHub_Async()
    {
        NormalizedCultureInfo.EnsureNormalizedCultureInfo( "fr" );

        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( CrisDirectory ),
                                              typeof( RawCrisReceiver ),
                                              typeof( CrisCultureService ),
                                              typeof( NormalizedCultureInfo ),
                                              typeof( ICultureCommand ),
                                              typeof( ICultureAmbientValues ),
                                              typeof( FakeCommandHandler ) );
        await using var auto = (await configuration.RunSuccessfullyAsync()).CreateAutomaticServices();
        auto.Services.GetRequiredService<IEnumerable<IHostedService>>().ShouldHaveSingleItem( "Required to initialize the Global Service Provider." );

        using( var scope = auto.Services.CreateScope() )
        {
            var s = scope.ServiceProvider;

            var poco = s.GetRequiredService<PocoDirectory>();
            var cmd = poco.Create<ICultureCommand>( c => c.CurrentCultureName = "fr" );

            var ambient = s.GetRequiredService<AmbientServiceHub>();
            ambient.GetCurrentValue<ExtendedCultureInfo>().ShouldBeSameAs( NormalizedCultureInfo.CodeDefault,
                "No global ConfigureServices, NormalizedCultureInfoUbiquitousServiceDefault has done its job." );

            var receiver = s.GetRequiredService<RawCrisReceiver>();
            var validationResult = await receiver.IncomingValidateAsync( TestHelper.Monitor, s, cmd );

            Throw.DebugAssert( validationResult.AmbientServiceHub != null );

            validationResult.AmbientServiceHub.GetCurrentValue<ExtendedCultureInfo>().Name.ShouldBe( "fr" );
        }
    }


}
