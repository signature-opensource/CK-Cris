using CK.Core;
using CK.Cris.DynamicConfiguration;
using CK.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Shouldly;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using static CK.Testing.MonitorTestHelper;

namespace CK.Cris.Executor.Tests;

[TestFixture]
public class DynamicConfigurationTests
{
    // A configurable singleton with run values: its own, and the ones of a nested model.
    [ConfigurableSingleton( "Fake" )]
    public sealed class FakeSettings : IConfigurableSingletonAutoService
    {
        int _runnerCount = 1;

        [Run]
        public int RunnerCount
        {
            get => _runnerCount;
            set
            {
                Throw.CheckOutOfRangeArgument( value >= 1 );
                _runnerCount = value;
            }
        }

        public FakeOptions Options { get; init; } = new FakeOptions();
    }

    public sealed class FakeOptions : IConfigurationModel
    {
        [Run]
        public TimeSpan Delay { get; set; }

        [Run]
        public DayOfWeek Day { get; set; }
    }

    // A configurable real object can have run values too.
    [ConfigurableRealObject( "FakeServer" )]
    public class FakeServer : IConfigurableRealObject
    {
        [Run]
        public int Port { get; set; } = 80;
    }

    // A configurable singleton without run value (like the "Globalization" singleton).
    [ConfigurableSingleton( "NoRun" )]
    public sealed class NoRunSettings : IConfigurableSingletonAutoService
    {
        [Compile]
        public string? Name { get; init; }
    }

    public sealed class FakeStore : IDynamicConfigurationStore
    {
        public Dictionary<string, DynamicConfigurationRecord> Records { get; } = new( StringComparer.OrdinalIgnoreCase );

        public IReadOnlyDictionary<string, DynamicConfigurationRecord> Load( IActivityMonitor monitor ) => new Dictionary<string, DynamicConfigurationRecord>( Records );

        public void Save( IActivityMonitor monitor, IReadOnlyDictionary<string, DynamicConfigurationRecord> records )
        {
            Records.Clear();
            foreach( var (k, v) in records ) Records.Add( k, v );
        }
    }

    static IConfiguration Configuration( params (string Key, string Value)[] values )
    {
        var d = new Dictionary<string, string?>();
        foreach( var (k, v) in values ) d[k] = v;
        return new ConfigurationBuilder().AddInMemoryCollection( d ).Build();
    }

    // The host gives its configuration to its startup services: the generated code reads the start values from it.
    static SimpleServiceContainer Startup( IConfiguration configuration )
    {
        var startup = new SimpleServiceContainer();
        startup.Add( typeof( IConfiguration ), configuration );
        return startup;
    }

    [Test]
    public async Task the_directory_has_the_run_values_of_the_configurable_singletons_and_real_objects_Async()
    {
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( FakeSettings ), typeof( FakeServer ), typeof( NoRunSettings ), typeof( RunPropertyDirectory ) );
        await using var auto = (await configuration.RunSuccessfullyAsync()).CreateAutomaticServices();
        var directory = auto.Services.GetRequiredService<RunPropertyDirectory>();
        // The path of a run value: the name of its configurable type, then its path in the model.
        directory.Properties.Select( p => p.Path ).ShouldBe( ["Fake:Options:Day", "Fake:Options:Delay", "Fake:RunnerCount", "FakeServer:Port"] );
        directory.Find( "fake:runnercount" ).ShouldNotBeNull().ValueType.ShouldBe( typeof( int ) );
        // The accessors reach the instances of the App.
        var server = auto.Services.GetRequiredService<FakeServer>();
        directory.Find( "FakeServer:Port" )!.GetValue( auto.Services ).ShouldBe( 80 );
        directory.Find( "FakeServer:Port" )!.SetValue( auto.Services, 443 );
        server.Port.ShouldBe( 443 );
    }

    [Test]
    public async Task the_run_values_are_configured_at_start_changed_recorded_and_restricted_Async()
    {
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( FakeSettings ), typeof( FakeStore ), typeof( DynamicConfigurationService ), typeof( RunPropertyDirectory ) );
        // What the App builder writes for a "$LOCK": { "Fake:Options:Delay": "Init" } (the same path in the host).
        configuration.FirstBinPath.LockedRunValues.Add( "Fake:Options:Delay" );
        var config = Configuration( ("Fake:RunnerCount", "3"), ("Fake:Options:Delay", "00:00:02") );
        await using var auto = (await configuration.RunSuccessfullyAsync()).LoadMap().CreateAutomaticServices( startupServices: Startup( config ), configureServices: services =>
        {
            services.AddSingleton( config );
        } );
        var services = auto.Services;
        var settings = services.GetRequiredService<FakeSettings>();
        var store = services.GetRequiredService<FakeStore>();
        var directory = services.GetRequiredService<RunPropertyDirectory>();
        directory.Properties.Select( p => (p.Path, p.IsRun) ).ShouldBe( [("Fake:Options:Day", true), ("Fake:Options:Delay", false), ("Fake:RunnerCount", true)] );

        // Configured at start by the generated code (the restricted one too): the service has nothing to do.
        settings.RunnerCount.ShouldBe( 3 );
        settings.Options.Delay.ShouldBe( TimeSpan.FromSeconds( 2 ) );
        var service = services.GetRequiredService<DynamicConfigurationService>();
        service.Initialize( TestHelper.Monitor );
        settings.RunnerCount.ShouldBe( 3 );

        // Changed (a number or a string), recorded with the configured value it overrides.
        service.Configure( TestHelper.Monitor, "fake:runnerCount", 5.0, "3", out var message ).ShouldBeTrue( message );
        settings.RunnerCount.ShouldBe( 5 );
        store.Records["Fake:RunnerCount"].ShouldBe( new DynamicConfigurationRecord( "5", "3" ) );
        service.Configure( TestHelper.Monitor, "Fake:Options:Day", "friday", "Sunday", out message ).ShouldBeTrue( message );
        settings.Options.Day.ShouldBe( DayOfWeek.Friday );

        // The optimistic concurrency, the validation of the setter, the restricted and the unknown properties.
        service.Configure( TestHelper.Monitor, "Fake:RunnerCount", 6, 3, out message ).ShouldBeFalse();
        message.ShouldContain( "is '5'" );
        service.Configure( TestHelper.Monitor, "Fake:RunnerCount", 0, 5, out message ).ShouldBeFalse();
        settings.RunnerCount.ShouldBe( 5 );
        service.Configure( TestHelper.Monitor, "Fake:Options:Day", "Someday", "Friday", out message ).ShouldBeFalse();
        message.ShouldContain( "is not a value of DayOfWeek" );
        service.Configure( TestHelper.Monitor, "Fake:Options:Delay", "00:00:05", "00:00:02", out message ).ShouldBeFalse();
        message.ShouldContain( "the configuration restricts it" );
        service.Configure( TestHelper.Monitor, "Fake:Nope", 1, null, out message ).ShouldBeFalse();

        // At the next start, the generated code sets the configured value again, then the recorded change wins over the
        // unchanged configured value...
        settings.RunnerCount = 3;
        settings.Options.Day = DayOfWeek.Sunday;
        var restarted = new DynamicConfigurationService( services, config, directory, store );
        restarted.Initialize( TestHelper.Monitor );
        settings.RunnerCount.ShouldBe( 5 );
        settings.Options.Day.ShouldBe( DayOfWeek.Friday );
        // ...and a configured value changed since then wins (the latest decision): the generated code sets it, the
        // record is dropped.
        settings.RunnerCount = 4;
        var changed = new DynamicConfigurationService( services, Configuration( ("Fake:RunnerCount", "4") ), directory, store );
        changed.Initialize( TestHelper.Monitor );
        settings.RunnerCount.ShouldBe( 4 );
        store.Records.ShouldNotContainKey( "Fake:RunnerCount" );
        settings.Options.Day.ShouldBe( DayOfWeek.Friday );
    }

    [Test]
    public async Task an_invalid_configured_run_value_fails_the_start_Async()
    {
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( FakeSettings ), typeof( RunPropertyDirectory ) );
        // The setter of a run value validates: its error is an error of the configuration of the services.
        await configuration.GetFailedAutomaticServicesAsync( "Invalid configuration of 'Fake':",
                                                             startupServices: Startup( Configuration( ("Fake:RunnerCount", "0") ) ) );
    }

    [Test]
    public async Task the_CrisExecutionHost_starts_with_its_configured_runners_and_follows_its_configuration_Async()
    {
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( CrisExecutionHost ), typeof( RunPropertyDirectory ) );
        await using var auto = (await configuration.RunSuccessfullyAsync()).LoadMap().CreateAutomaticServices( startupServices: Startup( Configuration( ("CrisExecutionHost:ParallelRunnerCount", "3") ) ) );
        var services = auto.Services;
        var settings = services.GetRequiredService<CrisExecutionHostConfiguration>();
        settings.ParallelRunnerCount.ShouldBe( 3 );
        // The host received its configuration configured: it starts its runners (in the background).
        var host = services.GetRequiredService<CrisExecutionHost>();
        await WaitForAsync( () => host.ParallelRunnerCount == 3 );
        // Its run value is in the directory: a change of the configuration object is followed by the host.
        var p = services.GetRequiredService<RunPropertyDirectory>().Find( "CrisExecutionHost:ParallelRunnerCount" ).ShouldNotBeNull();
        p.SetValue( services, 2 );
        settings.ParallelRunnerCount.ShouldBe( 2 );
        await WaitForAsync( () => host.ParallelRunnerCount == 2 );
        // Setting the count of the host sets its configuration (the setter validates).
        host.ParallelRunnerCount = 1;
        settings.ParallelRunnerCount.ShouldBe( 1 );
        await WaitForAsync( () => host.ParallelRunnerCount == 1 );
        Should.Throw<ArgumentOutOfRangeException>( () => host.ParallelRunnerCount = 0 );

        static async Task WaitForAsync( Func<bool> condition )
        {
            for( int i = 0; i < 200 && !condition(); ++i ) await Task.Delay( 25 );
            condition().ShouldBeTrue();
        }
    }
}
