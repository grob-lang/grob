using Grob.Compiler.Ast;
using Grob.Core;

namespace Grob.Compiler;

// -----------------------------------------------------------------------
// A lambda written at a typed site takes that site's function type (D-465).
//
// A lambda's descriptor carries the return its body gives: () => 1 is fn(): int.
// Every function type is compared invariantly (D-326, D-461), so a lambda held in
// a binding, an element or a field is the type its body gave it. Where the lambda
// literal is written at a site whose function type is known (a binding's
// annotation, an assignment, an argument, a struct field, a parameter default, a
// return, or an element of a typed array of functions), its results are checked
// once against that type's return by the value rules. On a fit the lambda is that
// type from then on, and an int result meeting a float return is widened in the
// lambda's own chunk (LambdaExpr.WidensResultToFloat).
// -----------------------------------------------------------------------
public sealed partial class TypeChecker {
    /// <summary>
    /// The function shape <paramref name="value"/> has at a site typed
    /// <paramref name="target"/>: the target itself when the value is a lambda literal that
    /// fits it (<see cref="TryAdoptLambda"/>), otherwise the value's own descriptor.
    /// </summary>
    private FunctionTypeDescriptor? DescriptorAtSite(Expression value, FunctionTypeDescriptor? target) =>
        target is not null && Ungrouped(value) is LambdaExpr lambda && TryAdoptLambda(lambda, target)
            ? target
            : ExpressionDescriptor(value);

    /// <summary>
    /// Takes an array literal written at a site typed as an array of functions as that array:
    /// each lambda element adopts the element function type, and when every element then has
    /// it, the literal's descriptor carries that shape. Any other value, or a literal with an
    /// element of another shape, is left as it was, to be compared invariantly (D-351).
    /// </summary>
    private void AdoptArrayLiteralTarget(Expression value, ArrayTypeDescriptor? target) {
        if (target?.ElementFunctionDescriptor is not { } shape ||
                Ungrouped(value) is not ArrayLiteralExpr literal ||
                !_arrayLiteralDescriptors.TryGetValue(literal, out ArrayTypeDescriptor? own) ||
                !literal.Elements.All(element => shape.Equals(DescriptorAtSite(element, shape)))) {
            return;
        }
        _arrayLiteralDescriptors[literal] = new ArrayTypeDescriptor(
            own.ElementKind, own.ElementNamedTypeName, own.ElementArrayDescriptor, shape);
    }

    /// <summary>
    /// <see cref="ArrayElementAssignable"/> for <paramref name="value"/> at a site expecting an
    /// array described by <paramref name="target"/>, once an array literal of lambdas written
    /// there has taken the target's element function type (<see cref="AdoptArrayLiteralTarget"/>).
    /// </summary>
    private bool ArrayElementAssignableAtSite(Expression value, ArrayTypeDescriptor? target) {
        AdoptArrayLiteralTarget(value, target);
        return ArrayElementAssignable(ArrayDescriptorOf(value), target);
    }

    /// <summary>
    /// Takes <paramref name="lambda"/> as the function type <paramref name="target"/> when it
    /// fits it: the same arity, each parameter the same type or Unknown, as the invariant
    /// comparison has it, and each result the lambda can give assignable to the target's
    /// return by the value rules, so <c>() =&gt; 1</c> fits <c>fn(): float</c> and
    /// <c>() =&gt; nil</c> fits <c>fn(): int?</c>. A result that is itself a lambda literal
    /// must fit the returned function type in turn. On a fit the lambda's descriptor becomes
    /// the target, and the lambda widens an <c>int</c> result when the target returns
    /// <c>float</c>; otherwise nothing changes and the site's own comparison refuses it.
    /// </summary>
    private bool TryAdoptLambda(LambdaExpr lambda, FunctionTypeDescriptor target) {
        if (!_lambdaDescriptors.TryGetValue(lambda, out FunctionTypeDescriptor? own)) return false;
        if (!ParametersAssignable(own, target) || !LambdaResultsFit(lambda, own, target)) return false;
        _lambdaDescriptors[lambda] = target;
        lambda.WidensResultToFloat = KnownReturn(target).Type == GrobType.Float;
        return true;
    }

    /// <summary>
    /// Whether every result of <paramref name="lambda"/> fits <paramref name="target"/>'s
    /// return. A return that is not a function type is compared with the lambda's combined
    /// result as a value (<see cref="ResultAssignableAsValue"/>); a function-typed return is
    /// compared result by result, so a lambda literal among them can adopt it.
    /// </summary>
    private bool LambdaResultsFit(LambdaExpr lambda, FunctionTypeDescriptor own, FunctionTypeDescriptor target) {
        ShapePosition targetReturn = KnownReturn(target);
        if (targetReturn.Shape is not { } targetShape) {
            return ResultAssignableAsValue(KnownReturn(own), targetReturn);
        }
        return _lambdaResults.TryGetValue(lambda, out List<LambdaReturn>? results) &&
            results.TrueForAll(result => ResultFitsFunctionReturn(result, targetReturn.Type, targetShape));
    }

    /// <summary>
    /// Whether one result of a lambda fits a function-typed return of kind
    /// <paramref name="targetKind"/> and shape <paramref name="targetShape"/>: a lambda literal
    /// by adopting the shape, a result of unknown kind permissively, <c>nil</c> by the value
    /// rules, and any other function value by its shape, compared invariantly.
    /// </summary>
    private bool ResultFitsFunctionReturn(LambdaReturn result, GrobType targetKind, FunctionTypeDescriptor targetShape) {
        if (result.Value is { } value && Ungrouped(value) is LambdaExpr inner) return TryAdoptLambda(inner, targetShape);
        if (result.Kind == GrobType.Unknown) return true;
        if (!TypesAreAssignable(result.Kind, targetKind)) return false;
        return result.Kind is not (GrobType.Function or GrobType.NullableFunction) ||
            (result.Descriptor is not null && DescriptorsAreAssignable(result.Descriptor, targetShape));
    }
}
