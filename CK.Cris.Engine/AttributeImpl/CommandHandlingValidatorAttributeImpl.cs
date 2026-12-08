using CK.Core;
using CK.Cris;
using CK.Engine.ReaDI;
using System.Reflection;

namespace CK.Setup.Cris;

[ReaDI]
sealed class CommandHandlingValidatorAttributeImpl : BaseHandlerAttributeImpl<CommandHandlingValidatorAttribute>
{
    private protected override void DoRegister( IActivityMonitor monitor,
                                                IStObjMap engineMap,
                                                CrisTypeRegistry registry,
                                                IStObjFinalClass impl,
                                                MethodInfo method )
    {
        registry.RegisterMultiTargetHandler( monitor, MultiTargetHandlerKind.CommandHandlingValidator, engineMap, impl, method, Attribute.FileName, Attribute.LineNumber );
    }
}
