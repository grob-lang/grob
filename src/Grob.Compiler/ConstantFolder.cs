using Grob.Compiler.Ast;
using Grob.Core;

namespace Grob.Compiler;

/// <summary>
/// Evaluates a compile-time constant expression (D-289) to its value, with the semantics the
/// same operators have at run time (D-473). The checker folds each <c>const</c> with it to
/// report a fault as E0207; the compiler folds with it to inline the value (D-293), so the
/// two cannot disagree.
/// <para>
/// An <c>int</c> operand beside a <c>float</c> one is widened, as the operators widen it at
/// run time. Integer arithmetic is checked, and a zero divisor of either kind is a fault, as
/// at run time (D-273), never Infinity or NaN. <c>==</c> and <c>!=</c> compare by IEEE 754,
/// as the <c>Equal</c> and <c>NotEqual</c> opcodes do.
/// </para>
/// </summary>
/// <param name="resolveConst">
/// Gives the folded value of a referenced <c>const</c>, or <see langword="null"/> when it has
/// none, such as one whose own fold faulted. A reference to it is then unresolved.
/// </param>
internal sealed class ConstantFolder(Func<ConstDecl, GrobValue?> resolveConst) {
    /// <summary>
    /// Folds a <c>const</c>'s value to the annotation's type: an <c>int</c> constant annotated
    /// <c>float</c> is the float. A <c>const</c> emits no code and every reference inlines the
    /// folded value, so the conversion is made once here, not with an opcode at each use.
    /// </summary>
    public ConstantFoldResult FoldDeclaration(ConstDecl decl) {
        ConstantFoldResult result = Fold(decl.Value);
        return result.Value is { IsInt: true } value && decl.AnnotatedType is { Name: "float", IsNullable: false }
            ? ConstantFoldResult.Of(GrobValue.FromFloat(value.AsInt()))
            : result;
    }

    /// <summary>Folds <paramref name="expr"/>.</summary>
    public ConstantFoldResult Fold(Expression expr) => expr switch {
        IntLiteralExpr e => ConstantFoldResult.Of(GrobValue.FromInt(e.Value)),
        FloatLiteralExpr e => ConstantFoldResult.Of(GrobValue.FromFloat(e.Value)),
        RawStringLiteralExpr e => ConstantFoldResult.Of(GrobValue.FromString(e.Value)),
        // A double-quoted string with no ${} parts parses as an all-text InterpolatedStringExpr.
        InterpolatedStringExpr istr when istr.Parts.All(p => p is StringTextPart)
            => ConstantFoldResult.Of(GrobValue.FromString(
                string.Concat(istr.Parts.OfType<StringTextPart>().Select(p => p.Text)))),
        BoolLiteralExpr e => ConstantFoldResult.Of(GrobValue.FromBool(e.Value)),
        NilLiteralExpr => ConstantFoldResult.Of(GrobValue.Nil),
        GroupingExpr g => Fold(g.Inner),
        IdentifierExpr { Declaration: ConstDecl cd } => resolveConst(cd) is { } value
            ? ConstantFoldResult.Of(value)
            : ConstantFoldResult.Unresolved,
        BinaryExpr b => FoldBinary(b),
        UnaryExpr u => FoldUnary(u),
        _ => ConstantFoldResult.Unresolved,
    };

    private ConstantFoldResult FoldBinary(BinaryExpr b) {
        ConstantFoldResult left = Fold(b.Left);
        if (left.Value is not { } l) return UnfoldedLeft(b, left);
        // `&&` and `||` short-circuit at run time: an operand the left side decides is never
        // evaluated, so it is not folded and a fault in it is no fault.
        if (DecidesShortCircuit(b.Operator, l)) return left;
        ConstantFoldResult right = Fold(b.Right);
        if (right.Value is not { } r) return right;

        (l, r) = WidenMixedNumeric(l, r);
        return b.Operator switch {
            BinaryOperator.Add or BinaryOperator.Subtract or BinaryOperator.Multiply
                => FoldArithmetic(b, l, r),
            BinaryOperator.Divide or BinaryOperator.Modulo => FoldDivisive(b, l, r),
            BinaryOperator.Equal => ConstantFoldResult.Of(GrobValue.FromBool(l == r)),
            BinaryOperator.NotEqual => ConstantFoldResult.Of(GrobValue.FromBool(l != r)),
            BinaryOperator.Less or BinaryOperator.LessEqual
                or BinaryOperator.Greater or BinaryOperator.GreaterEqual
                => FoldComparison(b.Operator, l, r),
            // No short-circuit is needed: both operands are already folded constants.
            BinaryOperator.And when l.IsBool && r.IsBool => ConstantFoldResult.Of(GrobValue.FromBool(l.AsBool() && r.AsBool())),
            BinaryOperator.Or when l.IsBool && r.IsBool => ConstantFoldResult.Of(GrobValue.FromBool(l.AsBool() || r.AsBool())),
            _ => ConstantFoldResult.Unresolved,
        };
    }

    private ConstantFoldResult FoldUnary(UnaryExpr u) {
        ConstantFoldResult operand = Fold(u.Operand);
        if (operand.Value is not { } v) return operand;
        return u.Operator switch {
            UnaryOperator.Negate when v.IsInt => CheckedInt(u, () => checked(-v.AsInt())),
            UnaryOperator.Negate when v.IsFloat => ConstantFoldResult.Of(GrobValue.FromFloat(-v.AsFloat())),
            UnaryOperator.Not when v.IsBool => ConstantFoldResult.Of(GrobValue.FromBool(!v.AsBool())),
            _ => ConstantFoldResult.Unresolved,
        };
    }

    /// <summary>
    /// The result when the left operand did not fold. Its fault stands. When it is only
    /// unresolved, such as a reader of a constant whose own fold faulted, an operator that
    /// evaluates both operands still runs the right one, so a fault there is a cause of its
    /// own and is reported. Whether <c>&amp;&amp;</c> or <c>||</c> would run its right
    /// operand is unknown, so that one is not folded.
    /// </summary>
    private ConstantFoldResult UnfoldedLeft(BinaryExpr b, ConstantFoldResult left) {
        if (left.Fault != ConstantFoldFault.None || b.Operator is BinaryOperator.And or BinaryOperator.Or) {
            return left;
        }
        ConstantFoldResult right = Fold(b.Right);
        return right.Fault != ConstantFoldFault.None ? right : left;
    }

    /// <summary>Whether <paramref name="left"/> alone decides the result: <c>false &amp;&amp;</c> or <c>true ||</c>.</summary>
    private static bool DecidesShortCircuit(BinaryOperator op, GrobValue left) =>
        left.IsBool && (op == BinaryOperator.And ? !left.AsBool() : op == BinaryOperator.Or && left.AsBool());

    /// <summary>An <c>int</c> beside a <c>float</c> becomes a <c>float</c>, as at run time.</summary>
    private static (GrobValue Left, GrobValue Right) WidenMixedNumeric(GrobValue left, GrobValue right) {
        if (left.IsInt && right.IsFloat) return (GrobValue.FromFloat(left.AsInt()), right);
        if (left.IsFloat && right.IsInt) return (left, GrobValue.FromFloat(right.AsInt()));
        return (left, right);
    }

    /// <summary><c>+ - *</c>; <c>+</c> also concatenates two strings.</summary>
    private static ConstantFoldResult FoldArithmetic(BinaryExpr b, GrobValue l, GrobValue r) {
        if (l.IsInt && r.IsInt) {
            long a = l.AsInt(), c = r.AsInt();
            return b.Operator switch {
                BinaryOperator.Add => CheckedInt(b, () => checked(a + c)),
                BinaryOperator.Subtract => CheckedInt(b, () => checked(a - c)),
                _ => CheckedInt(b, () => checked(a * c)),
            };
        }
        if (l.IsFloat && r.IsFloat) {
            double a = l.AsFloat(), c = r.AsFloat();
            return ConstantFoldResult.Of(GrobValue.FromFloat(b.Operator switch {
                BinaryOperator.Add => a + c,
                BinaryOperator.Subtract => a - c,
                _ => a * c,
            }));
        }
        return b.Operator == BinaryOperator.Add && l.IsString && r.IsString
            ? ConstantFoldResult.Of(GrobValue.FromString(l.AsString() + r.AsString()))
            : ConstantFoldResult.Unresolved;
    }

    /// <summary>
    /// <c>/</c> and <c>%</c>. A zero divisor is a fault of either kind (D-273), and
    /// <c>long.MinValue</c> divided by <c>-1</c> overflows, as at run time.
    /// </summary>
    private static ConstantFoldResult FoldDivisive(BinaryExpr b, GrobValue l, GrobValue r) {
        bool divide = b.Operator == BinaryOperator.Divide;
        if (l.IsInt && r.IsInt) return FoldIntDivisive(b, divide, l.AsInt(), r.AsInt());
        if (l.IsFloat && r.IsFloat) return FoldFloatDivisive(b, divide, l.AsFloat(), r.AsFloat());
        return ConstantFoldResult.Unresolved;
    }

    private static ConstantFoldResult FoldIntDivisive(BinaryExpr b, bool divide, long a, long c) {
        if (c == 0L) {
            return ConstantFoldResult.Faulted(
                divide ? ConstantFoldFault.IntegerDivisionByZero : ConstantFoldFault.IntegerModuloByZero, b);
        }
        return divide ? CheckedInt(b, () => checked(a / c)) : CheckedInt(b, () => checked(a % c));
    }

    private static ConstantFoldResult FoldFloatDivisive(BinaryExpr b, bool divide, double a, double c) {
        // A constant pattern compares by IEEE 754, so -0.0 matches as well as 0.0 (D-273).
        if (c is 0.0) {
            return ConstantFoldResult.Faulted(
                divide ? ConstantFoldFault.FloatDivisionByZero : ConstantFoldFault.FloatModuloByZero, b);
        }
        return ConstantFoldResult.Of(GrobValue.FromFloat(divide ? a / c : a % c));
    }

    /// <summary>The ordering comparisons; strings compare by ordinal.</summary>
    private static ConstantFoldResult FoldComparison(BinaryOperator op, GrobValue l, GrobValue r) {
        if (l.IsFloat && r.IsFloat) {
            // Compared by operator, not CompareTo, so a NaN operand is false both ways as at run time.
            double a = l.AsFloat(), c = r.AsFloat();
            return ConstantFoldResult.Of(GrobValue.FromBool(op switch {
                BinaryOperator.Less => a < c,
                BinaryOperator.LessEqual => a <= c,
                BinaryOperator.Greater => a > c,
                _ => a >= c,
            }));
        }
        if (l.IsInt && r.IsInt) return OrderResult(op, l.AsInt().CompareTo(r.AsInt()));
        if (l.IsString && r.IsString) return OrderResult(op, string.CompareOrdinal(l.AsString(), r.AsString()));
        return ConstantFoldResult.Unresolved;
    }

    private static ConstantFoldResult OrderResult(BinaryOperator op, int order) =>
        ConstantFoldResult.Of(GrobValue.FromBool(op switch {
            BinaryOperator.Less => order < 0,
            BinaryOperator.LessEqual => order <= 0,
            BinaryOperator.Greater => order > 0,
            _ => order >= 0,
        }));

    /// <summary>Runs checked <c>int</c> arithmetic, turning an overflow into the fault.</summary>
    private static ConstantFoldResult CheckedInt(Expression site, Func<long> compute) {
        try {
            return ConstantFoldResult.Of(GrobValue.FromInt(compute()));
        } catch (OverflowException) {
            return ConstantFoldResult.Faulted(ConstantFoldFault.IntegerOverflow, site);
        }
    }
}
