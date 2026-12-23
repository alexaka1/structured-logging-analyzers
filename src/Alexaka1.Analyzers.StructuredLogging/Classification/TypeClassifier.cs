using Microsoft.CodeAnalysis;

namespace Alexaka1.Analyzers.StructuredLogging.Classification;

internal static class TypeClassifier
{
    // Bounds self-referential enumerables such as `class Node : IEnumerable<Node>`.
    private const int MaxElementDepth = 4;

    public static bool NeedsDestructuring(ITypeSymbol? type) => NeedsDestructuring(type, depth: 0);

    private static bool NeedsDestructuring(ITypeSymbol? type, int depth)
    {
        if (type is null ||
            type.SpecialType == SpecialType.System_String ||
            type.TypeKind == TypeKind.Error ||
            depth > MaxElementDepth)
        {
            return false;
        }

        if (type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
        {
            return NeedsDestructuring(((INamedTypeSymbol)type).TypeArguments[0], depth);
        }

        if (type is INamedTypeSymbol { TypeArguments.Length: 2 } named && IsDictionaryOrPair(named))
        {
            return NeedsDestructuring(named.TypeArguments[0], depth + 1) ||
                   NeedsDestructuring(named.TypeArguments[1], depth + 1);
        }

        if (type is IArrayTypeSymbol array)
        {
            return NeedsDestructuring(array.ElementType, depth + 1);
        }

        return TryGetEnumerableElement(type, out var element)
            ? NeedsDestructuring(element, depth + 1)
            : NeedsDestructuringCore(type, inspectingObjectItself: true);
    }

    private static bool IsDictionaryOrPair(INamedTypeSymbol type) =>
        type.MetadataName is "Dictionary`2" or "KeyValuePair`2" &&
        type.ContainingNamespace is
        {
            Name: "Generic",
            ContainingNamespace:
            {
                Name: "Collections",
                ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true }
            }
        };

    private static bool NeedsDestructuringCore(ITypeSymbol type, bool inspectingObjectItself)
    {
        if (type.SpecialType == SpecialType.System_Object)
        {
            return !inspectingObjectItself;
        }

        if (IsSerilogScalarClass(type))
        {
            return false;
        }

        // The runtime type of an interface or abstract class is unknown and often has a useful ToString().
        if (type.TypeKind != TypeKind.Class || (inspectingObjectItself && type.IsAbstract))
        {
            return false;
        }

        if (HasUsefulToString(type))
        {
            return false;
        }

        return type.BaseType is null || NeedsDestructuringCore(type.BaseType, inspectingObjectItself: false);
    }

    private static bool HasUsefulToString(ITypeSymbol type)
    {
        foreach (var member in type.GetMembers("ToString"))
        {
            if (member is IMethodSymbol
                {
                    IsStatic: false, Parameters.Length: 0, ReturnType.SpecialType: SpecialType.System_String
                } method &&
                method.IsOverride)
            {
                return true;
            }
        }

        return false;
    }

    // Serilog logs reflection members and delegates as scalars even with `@`.
    private static bool IsSerilogScalarClass(ITypeSymbol type) =>
        type.SpecialType is SpecialType.System_Delegate or SpecialType.System_MulticastDelegate ||
        (type.Name == "MemberInfo" &&
         type.ContainingNamespace is
         {
             Name: "Reflection",
             ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true }
         });

    private static bool TryGetEnumerableElement(ITypeSymbol type, out ITypeSymbol element)
    {
        element = null!;
        if (type is INamedTypeSymbol named &&
            named.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T &&
            named.TypeArguments.Length == 1)
        {
            element = named.TypeArguments[0];
            return true;
        }

        foreach (var iface in type.AllInterfaces)
        {
            if (iface.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T &&
                iface.TypeArguments.Length == 1)
            {
                element = iface.TypeArguments[0];
                return true;
            }
        }

        return false;
    }
}
