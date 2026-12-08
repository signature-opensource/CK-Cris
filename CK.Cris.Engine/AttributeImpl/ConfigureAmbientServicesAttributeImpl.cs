using CK.Core;
using CK.Cris;
using CK.Engine.ReaDI;
using System.Reflection;

namespace CK.Setup.Cris;

[ReaDI]
sealed class ConfigureAmbientServicesAttributeImpl : BaseHandlerAttributeImpl<ConfigureAmbientServicesAttribute>
{
    private protected override void DoRegister( IActivityMonitor monitor,
                                                IStObjMap engineMap,
                                                CrisTypeRegistry registry,
                                                IStObjFinalClass impl,
                                                MethodInfo method )
    {
        registry.RegisterMultiTargetHandler( monitor, MultiTargetHandlerKind.ConfigureAmbientServices, engineMap, impl, method, Attribute.FileName, Attribute.LineNumber );
    }
}
