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
    [ConfigurationSection( "Fake" )]
    public sealed class FakeHost : ISingletonAutoService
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

        [Run]
        public FakeOptions Options { get; } = new FakeOptions();
    }

    public sealed class FakeOptions
    {
        [Run]
        public TimeSpan Delay { get; set; }

        [Run]
        public DayOfWeek Day { get; set; }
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

    // A singleton that is its own model, without run property (like the "Globalization" singleton): not a service.
    [ConfigurationSection( "SelfModel" )]
    public sealed class SelfModelSingleton : IConfigurationModel
    {
        [Compile]
        public string? Name { get; init; }
    }

    [Test]
    public async Task a_section_without_run_property_needs_no_instance_Async()
    {
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( FakeHost ), typeof( SelfModelSingleton ), typeof( RunPropertyDirectory ) );
        await using var auto = (await configuration.RunSuccessfullyAsync()).CreateAutomaticServices();
        auto.Services.GetRequiredService<RunPropertyDirectory>().Properties.Select( p => p.Path )
            .ShouldBe( ["Singletons:Fake:Options:Day", "Singletons:Fake:Options:Delay", "Singletons:Fake:RunnerCount"] );
    }

    static IConfiguration Configuration( params (string Key, string Value)[] values )
    {
        var d = new Dictionary<string, string?>();
        foreach( var (k, v) in values ) d[k] = v;
        return new ConfigurationBuilder().AddInMemoryCollection( d ).Build();
    }

    [Test]
    public async Task the_run_properties_are_initialized_changed_recorded_and_restricted_Async()
    {
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( FakeHost ), typeof( FakeStore ), typeof( DynamicConfigurationService ), typeof( RunPropertyDirectory ) );
        // What the App builder writes for a "$LOCK": { "Singletons:Fake:Options:Delay": "Init" } (the same path in the host).
        configuration.FirstBinPath.LockedRunValues.Add( "Singletons:Fake:Options:Delay" );
        var config = Configuration( ("Singletons:Fake:RunnerCount", "3"), ("Singletons:Fake:Options:Delay", "00:00:02") );
        await using var auto = (await configuration.RunSuccessfullyAsync()).CreateAutomaticServices( configureServices: services =>
        {
            services.AddSingleton( config );
        } );
        var services = auto.Services;
        var host = services.GetRequiredService<FakeHost>();
        var store = services.GetRequiredService<FakeStore>();
        var directory = services.GetRequiredService<RunPropertyDirectory>();
        directory.Properties.Select( p => (p.Path, p.IsRun) ).ShouldBe( [("Singletons:Fake:Options:Day", true), ("Singletons:Fake:Options:Delay", false), ("Singletons:Fake:RunnerCount", true)] );

        // Initialized from the configuration (the restricted one too).
        var service = services.GetRequiredService<DynamicConfigurationService>();
        service.Initialize( TestHelper.Monitor );
        host.RunnerCount.ShouldBe( 3 );
        host.Options.Delay.ShouldBe( TimeSpan.FromSeconds( 2 ) );

        // Changed (a number or a string), recorded with the configured value it overrides.
        service.Configure( TestHelper.Monitor, "Singletons:fake:runnerCount", 5.0, "3", out var message ).ShouldBeTrue( message );
        host.RunnerCount.ShouldBe( 5 );
        store.Records["Singletons:Fake:RunnerCount"].ShouldBe( new DynamicConfigurationRecord( "5", "3" ) );
        service.Configure( TestHelper.Monitor, "Singletons:Fake:Options:Day", "friday", "Sunday", out message ).ShouldBeTrue( message );
        host.Options.Day.ShouldBe( DayOfWeek.Friday );

        // The optimistic concurrency, the validation of the setter, the restricted and the unknown properties.
        service.Configure( TestHelper.Monitor, "Singletons:Fake:RunnerCount", 6, 3, out message ).ShouldBeFalse();
        message.ShouldContain( "is '5'" );
        service.Configure( TestHelper.Monitor, "Singletons:Fake:RunnerCount", 0, 5, out message ).ShouldBeFalse();
        host.RunnerCount.ShouldBe( 5 );
        service.Configure( TestHelper.Monitor, "Singletons:Fake:Options:Day", "Someday", "Friday", out message ).ShouldBeFalse();
        message.ShouldContain( "is not a value of DayOfWeek" );
        service.Configure( TestHelper.Monitor, "Singletons:Fake:Options:Delay", "00:00:05", "00:00:02", out message ).ShouldBeFalse();
        message.ShouldContain( "the configuration restricts it" );
        service.Configure( TestHelper.Monitor, "Singletons:Fake:Nope", 1, null, out message ).ShouldBeFalse();

        // At the next start, the recorded value wins over the unchanged configured value...
        var restarted = new DynamicConfigurationService( services, config, directory, store );
        host.RunnerCount = 1;
        restarted.Initialize( TestHelper.Monitor );
        host.RunnerCount.ShouldBe( 5 );
        // ...and a configured value changed since then wins (the latest decision): the record is dropped.
        var changed = new DynamicConfigurationService( services, Configuration( ("Singletons:Fake:RunnerCount", "4") ), directory, store );
        changed.Initialize( TestHelper.Monitor );
        host.RunnerCount.ShouldBe( 4 );
        store.Records.ShouldNotContainKey( "Singletons:Fake:RunnerCount" );
        host.Options.Day.ShouldBe( DayOfWeek.Friday );
    }
}
