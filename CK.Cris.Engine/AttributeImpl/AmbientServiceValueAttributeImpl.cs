using CK.Core;
using CK.Cris;
using CK.Engine.ReaDI;
using CK.TypeCache;
using System.Linq;

namespace CK.Setup.Cris;

/// <summary>
/// Handles [AmbientServiceValue]. Checks that the property is nullable and
/// registers the property in the CrisTypeRegistry.
/// </summary>
[ReaDI]
sealed class AmbientServiceValueAttributeImpl : EngineAttributeImpl<CachedProperty, AmbientServiceValueAttribute>
{
    /// <summary>
    /// Registers the ambient value in the registry of the App. An App without <see cref="CK.Cris.CrisDirectory"/> has no
    /// registry: nothing is registered (the purely unified App holds the IPoco, never the directory).
    /// </summary>
    [ReaDI]
    public void Register( IActivityMonitor monitor, AppGenContext app, CrisTypeRegistry? crisTypeRegistry = null )
    {
        if( crisTypeRegistry == null ) return;
        var type = DecoratedItem.DeclaringType.Type;
        var prop = DecoratedItem.PropertyInfo;
        if( crisTypeRegistry.CrisPocoType == null )
        {
            monitor.Warn( $"AmbientService value '{type:C}.{prop.Name}' ignored as there are no CrisPoco types registered." );
            return;
        }
        var ownerType = crisTypeRegistry.TypeSystem.FindByType( type );
        if( ownerType == null || ownerType.ImplementationLess )
        {
            monitor.Trace( $"AmbientService value '{type:C}.{prop.Name}' ignored as the defining type is unused." );
            return;
        }
        ownerType = ownerType.NonNullable;
        if( ownerType is ISecondaryPocoType s ) ownerType = s.PrimaryPocoType;
        if( ownerType.Kind is not PocoTypeKind.PrimaryPoco and not PocoTypeKind.AbstractPoco
            || !ownerType.IsSubTypeOf( crisTypeRegistry.CrisPocoType ) )
        {
            monitor.Error( $"Invalid [AmbientServiceValue] '{ownerType.CSharpName}.{prop.Name}' on {ownerType.Kind}. Only ICrisPoco properties can be AmbientService values." );
            return;
        }
        // The owner can be a Primary or an Abstract Poco type. The [AmbientServiceValue] field is
        // a IBasePocoField.
        IBaseCompositeType owner = (IBaseCompositeType)ownerType;
        var f = owner.Fields.FirstOrDefault( f => f.Name == prop.Name );
        if( f == null )
        {
            // This should not happen. Defensive programming here.
            monitor.Error( $"[AmbientServiceValue] '{ownerType.CSharpName}.{prop.Name}' doesn't appear on '{ownerType}'. Available fields are: " +
                            $"{owner.Fields.Select( f => f.Name ).Concatenate()}." );
            return;
        }
        if( !f.Type.IsNullable )
        {
            monitor.Error( $"[AmbientServiceValue] '{f.Type.CSharpName} {ownerType.CSharpName}.{f.Name}' must be nullable. Ambient values must always be nullable." );
            return;
        }
        // On error, the registry logs it: the action fails.
        crisTypeRegistry.RegisterAmbientValueDefinitionField( monitor, owner, f, Attribute.IsSafe );
    }
}
