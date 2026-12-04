using Grob.Compiler.Ast;
using Grob.Core;

namespace Grob.Compiler;

/// <summary>
/// The receiver and index checks <see cref="VisitIndex"/> applies to every form of an index:
/// a read, an assignment, a compound assignment and an increment, which all resolve their
/// target through it (D-473). Only an array and a map can be indexed at run time, so before
/// D-473 any other receiver, and an array index of a kind other than <c>int</c>, type-checked
/// and then stopped the VM with an internal error.
/// </summary>
public sealed partial class TypeChecker {
    /// <summary>
    /// Checks the receiver's type and returns whether the index may be resolved against it.
    /// A known type with no index is E0018 (R-75), as a known non-function callee is E0017;
    /// a nullable array or map is E0101, as a nullable receiver of a member is, unless it is
    /// narrowed, and so is a receiver typed <c>nil</c>. A receiver of unknown type is not
    /// checked: nothing is known to refuse.
    /// </summary>
    private bool CheckIndexReceiver(IndexExpr node, GrobType receiverType) {
        switch (receiverType) {
            case GrobType.Array or GrobType.Map or GrobType.Unknown:
                return true;
            // A receiver already reported keeps its Error, so nothing above it reports again.
            case GrobType.Error:
                return false;
            case GrobType.NullableArray or GrobType.NullableMap or GrobType.Nil:
                EmitError(ErrorCatalog.E0101,
                    $"{IndexedSubject(node.Target)} has type '{TypeName(receiverType)}', so it may be nil and cannot be indexed. "
                  + "Narrow it with 'if (x != nil)' or unwrap it with '??' first.",
                    node.Range);
                return false;
            default:
                EmitError(ErrorCatalog.E0018,
                    $"{IndexedSubject(node.Target)} has type '{IndexedTypeName(node.Target, receiverType)}', which has no index; "
                  + "only an array or a map can be indexed.",
                    node.Range);
                return false;
        }
    }

    /// <summary>
    /// Checks the index against the receiver's key type: an array index is an <c>int</c> and
    /// a map key a <c>string</c> (R-93). A nullable one is E0104, any other kind E0001, as an
    /// assignment of the same value to a binding of the key type would be. An index of
    /// unknown type is not checked.
    /// </summary>
    private void CheckIndexType(IndexExpr node, GrobType receiverType, GrobType indexType) {
        (GrobType expected, string what) = receiverType == GrobType.Array
            ? (GrobType.Int, "An array index must be an 'int'")
            : (GrobType.String, "A map key must be a 'string'");
        if (indexType is GrobType.Unknown or GrobType.Error || indexType == expected) return;

        ErrorDescriptor code = PickAssignabilityError(indexType, expected);
        string fix = code == ErrorCatalog.E0104
            ? " Narrow it with 'if (x != nil)' or unwrap it with '??' first."
            : "";
        EmitError(code, $"{what}, not '{TypeName(indexType)}'.{fix}", node.Index.Range);
    }

    /// <summary>The subject of an E0018 or E0101 message: <c>'n'</c> for a binding, <c>The indexed value</c> otherwise.</summary>
    private static string IndexedSubject(Expression target) =>
        target is IdentifierExpr id ? $"'{id.Name}'" : "The indexed value";

    /// <summary>A struct receiver's type by its declared name (<c>Point</c>, <c>guid</c>), any other by its kind.</summary>
    private string IndexedTypeName(Expression target, GrobType receiverType) {
        if (receiverType is not (GrobType.Struct or GrobType.NullableStruct) || GetStructTypeName(target) is not { } name) {
            return TypeName(receiverType);
        }
        return receiverType == GrobType.NullableStruct ? name + "?" : name;
    }
}
