using Microsoft.CodeAnalysis;

namespace Alexaka1.Analyzers.StructuredLogging.Classification;

internal static class TypeClassifier
{
    // Bounds self-referential enumerables such as `class Node : IEnumerable<Node>`.
    private const int MaxElementDepth = 4;

    public static bool NeedsDestructuring(ITypeSymbol? type) => NeedsDestructuring(type, depth: 0);

    private static bool NeedsDestructuring(ITypeSymbol? type, int depth)
    {
        if (type is null || type.TypeKind == TypeKind.Error || depth > MaxElementDepth)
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

        if (IsPredefinedNumeric(type) ||
            type.SpecialType == SpecialType.System_String ||
            IsGuid(type) ||
            IsSerilogScalarClass(type))
        {
            return false;
        }

        if (type.TypeKind is TypeKind.Interface or TypeKind.Struct or TypeKind.Enum or TypeKind.TypeParameter
            or TypeKind.Pointer or TypeKind.Delegate)
        {
            return false;
        }

        if (type.TypeKind != TypeKind.Class)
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

    private static bool IsGuid(ITypeSymbol type)
    {
        return type.Name == "Guid" &&
               type.ContainingNamespace is { Name: "System", ContainingNamespace.IsGlobalNamespace: true };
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

    private static bool IsPredefinedNumeric(ITypeSymbol type)
    {
        switch (type.SpecialType)
        {
            case SpecialType.System_Byte:
            case SpecialType.System_SByte:
            case SpecialType.System_Int16:
            case SpecialType.System_UInt16:
            case SpecialType.System_Int32:
            case SpecialType.System_UInt32:
            case SpecialType.System_Int64:
            case SpecialType.System_UInt64:
            case SpecialType.System_Decimal:
            case SpecialType.System_Single:
            case SpecialType.System_Double:
            case SpecialType.System_Char:
            case SpecialType.System_IntPtr:
            case SpecialType.System_UIntPtr:
                return true;
            default:
                return false;
        }
    }

    private static bool TryGetEnumerableElement(ITypeSymbol type, out ITypeSymbol element)
    {
        element = null!;
        if (type.SpecialType == SpecialType.System_String)
        {
            return false;
        }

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
