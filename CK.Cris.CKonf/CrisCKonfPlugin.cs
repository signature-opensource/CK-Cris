using CK.Cris;

namespace CK.Setup.Cris;

/// <summary>
/// The configurator's plugin of CK.Cris: it analyzes the frontiers (<see cref="CrisFrontierConfiguration"/>) with
/// <see cref="CrisFrontierAnalyzer"/>.
/// </summary>
public sealed class CrisCKonfPlugin : ICKonfPlugin
{
    /// <inheritdoc />
    public void Register( ICKonfRegistry registry ) => registry.AddAnalyzer<CrisFrontierConfiguration>( new CrisFrontierAnalyzer() );
}
