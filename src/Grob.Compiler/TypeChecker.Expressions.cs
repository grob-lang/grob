using System.Diagnostics.CodeAnalysis;
using Grob.Compiler.Ast;
using Grob.Compiler.Binding;
using Grob.Core;
using Grob.Runtime;

namespace Grob.Compiler;

public sealed partial class TypeChecker {
    // -----------------------------------------------------------------------
    // Literals — return the exact scalar type so Increment D can choose opcodes.
    // -----------------------------------------------------------------------

    /// <inheritdoc/>
    public override GrobType VisitIntLiteral(IntLiteralExpr node) => GrobType.Int;

    /// <inheritdoc/>
    public override GrobType VisitFloatLiteral(FloatLiteralExpr node) => GrobType.Float;

    /// <inheritdoc/>
    /// <remarks>
    /// <see cref="StringLiteralExpr"/> is never produced by the parser — all
    /// <c>"..."</c> strings are represented as <see cref="InterpolatedStringExpr"/>.
    /// Kept as a defensive override; excluded from coverage because it is unreachable.
    /// </remarks>
    [ExcludeFromCodeCoverage(Justification = "StringLiteralExpr is never created by the parser; all double-quoted strings are InterpolatedStringExpr.")]
    public override GrobType VisitStringLiteral(StringLiteralExpr node) => GrobType.String;

    /// <inheritdoc/>
    public override GrobType VisitRawStringLiteral(RawStringLiteralExpr node) => GrobType.String;

    /// <inheritdoc/>
    public override GrobType VisitBoolLiteral(BoolLiteralExpr node) => GrobType.Bool;

    /// <inheritdoc/>
    public override GrobType VisitNilLiteral(NilLiteralExpr node) => GrobType.Nil;

    /// <inheritdoc/>
    public override GrobType VisitInterpolatedString(InterpolatedStringExpr node) {
        // D-279, E0102: interpolating a nullable expression is a compile error.
        // Each ${expr} slot is type-checked; if its resolved type is nullable the
        // slot is an error unless the expression itself has already resolved the
        // nullability (e.g. x ?? fallback → non-nullable).
        foreach (StringInterpolationPart part in node.Parts) {
            if (part is StringExpressionPart exprPart) {
                GrobType slotType = Visit(exprPart.Expression);
                if (GrobTypeHelpers.IsNullable(slotType)) {
                    EmitError(ErrorCatalog.E0102,
                        $"Interpolated expression has nullable type '{TypeName(slotType)}'; resolve with '??' before interpolating.",
                        exprPart.Range);
                }
            }
        }
        return GrobType.String;
    }

    // -----------------------------------------------------------------------
    // Identifier resolution (§3.1.1).
    // Sets ResolvedType and Declaration on the node; emits E1001 if undefined.
    // -----------------------------------------------------------------------

    /// <inheritdoc/>
    public override GrobType VisitIdentifier(IdentifierExpr node) {
        Symbol? symbol = LookupSymbol(node.Name);
        if (symbol is null) {
            EmitError(ErrorCatalog.E1001, $"Undefined identifier '{node.Name}'.", node.Range);
            node.ResolvedType = GrobType.Error;
            node.Declaration = UnresolvedDecl.Instance; // §3.1.1 invariant: Declaration is never null after type-check (D-311).
            return GrobType.Error;
        }
        // E2102 — a type name used bare in expression position without the required
        // '{ }' construction body (§10). The StructConstructionExpr parser handles the
        // brace case; reaching VisitIdentifier for a TypeDecl symbol means the braces
        // were omitted.
        if (symbol.DeclarationNode is TypeDecl) {
            EmitError(ErrorCatalog.E2102,
                $"Type '{node.Name}' cannot be used as a value; did you mean '{node.Name} {{ … }}'?",
                node.Range);
            node.ResolvedType = GrobType.Error;
            node.Declaration = UnresolvedDecl.Instance;
            return GrobType.Error;
        }

        // E1004 — a namespace name (math, path, …; D-342) used bare in value position.
        // Reaching VisitIdentifier for a NamespaceDecl symbol means the name was not the
        // receiver of a member access (VisitMemberAccess/VisitCall peek at the receiver
        // without visiting it, precisely so a valid `math.pi` never trips this arm). Same
        // shape as the TypeDecl arm above: Error type, UnresolvedDecl on the §3.1.1 path.
        if (symbol.DeclarationNode is NamespaceDecl) {
            EmitError(ErrorCatalog.E1004,
                $"Namespace '{node.Name}' cannot be used as a value; access a member such as '{node.Name}.…'.",
                node.Range);
            node.ResolvedType = GrobType.Error;
            node.Declaration = UnresolvedDecl.Instance;
            return GrobType.Error;
        }

        // D-381 — a bare reference to print/exit (no call at all, e.g. `y := print`).
        // _isCallCalleePosition is true only for the synchronous instant VisitCall visits
        // its own callee, so reaching here with it false means this is a genuine bare
        // reference, never a call — the call shape gets its own, more specific diagnostic
        // from CheckPrintExitCall. Same E1004 code and Error/UnresolvedDecl shape as the
        // NamespaceDecl arm above: a compile-time-only construct used where a value is
        // expected.
        if (symbol.DeclarationNode is BuiltinDecl { BuiltinName: "print" or "exit" } && !_isCallCalleePosition) {
            EmitError(ErrorCatalog.E1004,
                $"'{node.Name}' cannot be used as a value; it is only valid as a call, e.g. '{node.Name}(...)'.",
                node.Range);
            node.ResolvedType = GrobType.Error;
            node.Declaration = UnresolvedDecl.Instance;
            return GrobType.Error;
        }

        // Flow-sensitive narrowing (§6): inside an `if (x != nil)` block a binding
        // is narrowed from T? to T. Use the narrowed type when one is active for
        // this name; the declaration is unchanged (§3.1.1 still holds).
        GrobType resolvedType = _narrowedTypes.TryGetValue(node.Name, out GrobType narrowed)
            ? narrowed
            : symbol.Type;
        node.ResolvedType = resolvedType;
        node.Declaration = symbol.DeclarationNode;
        return resolvedType;
    }

    // -----------------------------------------------------------------------
    // Unary expressions.
    // -----------------------------------------------------------------------

    /// <inheritdoc/>
    public override GrobType VisitUnary(UnaryExpr node) {
        GrobType operand = Visit(node.Operand);
        if (operand == GrobType.Error) return GrobType.Error; // cascade suppression

        return node.Operator switch {
            UnaryOperator.Negate when operand == GrobType.Int => GrobType.Int,
            UnaryOperator.Negate when operand == GrobType.Float => GrobType.Float,
            UnaryOperator.Not when operand == GrobType.Bool => GrobType.Bool,
            // Unknown operand (e.g. lambda parameter) — be permissive; propagate Unknown.
            _ when operand == GrobType.Unknown => GrobType.Unknown,
            UnaryOperator.Negate => EmitErrorAndReturn(ErrorCatalog.E0002,
                $"Operator '-' cannot be applied to type '{TypeName(operand)}'.", node.Range),
            UnaryOperator.Not => EmitErrorAndReturn(ErrorCatalog.E0002,
                $"Operator '!' cannot be applied to type '{TypeName(operand)}'.", node.Range),
            _ => ThrowUnknownUnaryOperator(node),
        };
    }

    // -----------------------------------------------------------------------
    // Binary expressions — arithmetic, comparison, logical.
    // The resolved type is exact (Int vs Float vs String vs Bool) so Increment D
    // can select AddInt / AddFloat / Concat without any further inspection.
    // -----------------------------------------------------------------------

    /// <inheritdoc/>
    public override GrobType VisitBinary(BinaryExpr node) {
        GrobType left = Visit(node.Left);
        GrobType right = Visit(node.Right);

        // Cascade suppression: if either side already errored, suppress derived diagnostics.
        if (left == GrobType.Error || right == GrobType.Error) return GrobType.Error;

        if (IsComparisonOperator(node.Operator)) return ResolveComparison(node, left, right);
        if (node.Operator == BinaryOperator.And || node.Operator == BinaryOperator.Or) return ResolveLogical(node, left, right);
        if (node.Operator == BinaryOperator.NilCoalesce) {
            // Recorded for the compiler, which reads it when the ?? is an operand (D-456).
            node.NilCoalesceType = ResolveNilCoalesce(node, left, right);
            return node.NilCoalesceType;
        }

        return ResolveArithmetic(node, left, right);
    }

    private GrobType ResolveArithmetic(BinaryExpr node, GrobType left, GrobType right) {
        // string + string → string (Concat)
        if (node.Operator == BinaryOperator.Add && left == GrobType.String && right == GrobType.String) {
            return GrobType.String;
        }

        // int op int → int (including int / int → int, truncating)
        if (left == GrobType.Int && right == GrobType.Int) return GrobType.Int;

        // float op float → float
        if (left == GrobType.Float && right == GrobType.Float) return GrobType.Float;

        // int op float or float op int → float (only implicit conversion in Grob)
        if ((left == GrobType.Int && right == GrobType.Float) ||
            (left == GrobType.Float && right == GrobType.Int)) {
            return GrobType.Float;
        }

        // D-380: a void-returning call (arr.each(...), a mutating array/map member) is
        // statically Unknown like any other unresolvable operand, but it is never a
        // legitimate arithmetic operand — reject before the permissive Unknown pass-through
        // below, joining the Struct/Function combinatorial reject with the same code and
        // message shape. Extracted to a guard-clause helper to keep this method's cognitive
        // complexity under the analyser bar.
        if (RejectVoidArithmeticOperand(node, left, right) is GrobType voidRejection) return voidRejection;

        // One or both operands are of unknown type (e.g. a lambda parameter whose type
        // is inferred at the call site, or a deferred member type).  Be permissive and
        // propagate Unknown — the VM will validate types at runtime — but only when the
        // known operand suits the operator (D-450): the compiler takes the opcode from it,
        // and no opcode exists for any other.
        if (left == GrobType.Unknown || right == GrobType.Unknown) return ResolveUnknownArithmetic(node, left, right);

        // All other combinations are type errors — e.g. int + string.
        return EmitErrorAndReturn(ErrorCatalog.E0002,
            $"Operator '{OperatorSymbol(node.Operator)}' cannot be applied to types '{TypeName(left)}' and '{TypeName(right)}'.",
            node.Range);
    }

    /// <summary>
    /// Rejects a void-returning <see cref="CallExpr"/> arithmetic operand (D-380) —
    /// <c>arr.each(...)</c>, or one of the array/map mutating members — with E0002, or
    /// returns <see langword="null"/> when neither operand is void so
    /// <see cref="ResolveArithmetic"/> falls through to its permissive Unknown pass-through
    /// unchanged. <see cref="CallExpr.IsVoidReturn"/> is the only way to distinguish a
    /// genuinely void call from the other permissive-Unknown operand sources, since
    /// <see cref="GrobType"/> has no <c>Void</c> variant.
    /// </summary>
    private GrobType? RejectVoidArithmeticOperand(BinaryExpr node, GrobType left, GrobType right) {
        bool leftVoid = IsVoidCall(node.Left);
        bool rightVoid = IsVoidCall(node.Right);
        if (!leftVoid && !rightVoid) return null;

        return EmitErrorAndReturn(ErrorCatalog.E0002,
            $"Operator '{OperatorSymbol(node.Operator)}' cannot be applied to types " +
            $"'{(leftVoid ? "void" : TypeName(left))}' and '{(rightVoid ? "void" : TypeName(right))}'.",
            node.Range);
    }

    /// <summary>
    /// Reports whether <paramref name="expr"/> is a void-returning <see cref="CallExpr"/>
    /// (D-380), looking through any number of enclosing <see cref="GroupingExpr"/> layers.
    /// The unwrap matters: <c>GroupingExpr</c> is a real node the parser emits, so
    /// <c>(arr.each(f)) + 1</c> would otherwise slip past the void reject into the
    /// permissive <c>Unknown</c> pass-through and crash the VM at runtime — the precise
    /// failure D-380 closes for the unparenthesised form (CodeRabbit review, PR #167).
    /// Mirrors the grouping unwrap <c>ExpressionDescriptor</c>/<c>ArrayDescriptorOf</c>
    /// and <c>CheckCondition</c> already perform.
    /// </summary>
    private static bool IsVoidCall(Expression expr) {
        while (expr is GroupingExpr grouping) expr = grouping.Inner;
        return expr is CallExpr { IsVoidReturn: true };
    }

    /// <summary>
    /// Resolves arithmetic with an operand of unknown type (D-450). The known operand must
    /// suit the operator, and the result has the known operand's type, as the compiler
    /// takes it, so an operator applied to the result is checked against the type the
    /// compiler chooses its opcode from. With two unknown operands the result stays
    /// <see cref="GrobType.Unknown"/>.
    /// </summary>
    private GrobType ResolveUnknownArithmetic(BinaryExpr node, GrobType left, GrobType right) {
        GrobType known = KnownOperandType(left, right);
        return SuitsArithmetic(node.Operator, known) ? known : RejectKnownOperand(node, left, right);
    }

    /// <summary>
    /// The type of the operand that is not <see cref="GrobType.Unknown"/>, or
    /// <see cref="GrobType.Unknown"/> when both are.
    /// </summary>
    private static GrobType KnownOperandType(GrobType left, GrobType right) =>
        left == GrobType.Unknown ? right : left;

    /// <summary>
    /// Whether an arithmetic operator has an opcode for <paramref name="known"/>, the type
    /// of its one known operand (D-450): <c>+</c> for an <c>int</c>, a <c>float</c> or a
    /// <c>string</c>, the other operators for an <c>int</c> or a <c>float</c>. Two unknown
    /// operands leave nothing to check.
    /// </summary>
    private static bool SuitsArithmetic(BinaryOperator op, GrobType known) => known switch {
        GrobType.Unknown or GrobType.Int or GrobType.Float => true,
        GrobType.String => op == BinaryOperator.Add,
        _ => false,
    };

    /// <summary>
    /// Whether a relational operator has an opcode for the one known operand of
    /// <paramref name="node"/> (D-450): an <c>int</c>, a <c>float</c>, a <c>string</c> or
    /// a <c>date</c>, the types two known operands may be ordered by.
    /// </summary>
    private bool SuitsOrdering(BinaryExpr node, GrobType left, GrobType right) {
        bool leftKnown = left != GrobType.Unknown;
        return KnownOperandType(left, right) switch {
            GrobType.Unknown or GrobType.Int or GrobType.Float or GrobType.String => true,
            GrobType.Struct => GetStructTypeName(leftKnown ? node.Left : node.Right) == DateLayout.TypeName,
            _ => false,
        };
    }

    /// <summary>
    /// Reports E0002 at the known operand of <paramref name="node"/>, whose other operand
    /// is of unknown type, when the operator has no opcode for it (D-450).
    /// </summary>
    private GrobType RejectKnownOperand(BinaryExpr node, GrobType left, GrobType right) {
        bool leftKnown = left != GrobType.Unknown;
        return EmitErrorAndReturn(ErrorCatalog.E0002,
            $"Operator '{OperatorSymbol(node.Operator)}' cannot be applied to type '{TypeName(KnownOperandType(left, right))}'.",
            (leftKnown ? node.Left : node.Right).Range);
    }

    /// <summary>
    /// Resolves a comparison with an operand of unknown type: <c>==</c> and <c>!=</c> take
    /// any other operand, and a relational operator one it has an opcode for (D-450).
    /// </summary>
    private GrobType ResolveUnknownComparison(BinaryExpr node, GrobType left, GrobType right) =>
        node.Operator is BinaryOperator.Equal or BinaryOperator.NotEqual || SuitsOrdering(node, left, right)
            ? GrobType.Bool
            : RejectKnownOperand(node, left, right);

    private GrobType ResolveComparison(BinaryExpr node, GrobType left, GrobType right) {
        // An operand of unknown type (e.g. an array element, whose element type is
        // untracked until generics) is permissive: a comparison always yields bool.
        // '==' / '!=' compile to the type-agnostic Equal/NotEqual and take any operand; a
        // relational operator takes its opcode from the known operand, so that operand
        // must be one two known operands may be ordered by (D-450).
        if (left == GrobType.Unknown || right == GrobType.Unknown) return ResolveUnknownComparison(node, left, right);

        // == and != accept same-type operands or mixed numeric operands.
        if (node.Operator == BinaryOperator.Equal || node.Operator == BinaryOperator.NotEqual) {
            // D-357/D-367: annotate (never gate on) whether this is specifically a
            // date-vs-date pair — the compiler's signal to select EqualDate instead of
            // the generic Equal. Struct-vs-Struct acceptance below stays permissive for
            // every other pairing (D-169); this is a pure annotation write. Covers both
            // Struct-vs-Struct and NullableStruct-vs-NullableStruct (date? is an
            // already-supported nullable type, CodeRabbit review PR #157) — but not a
            // mixed Struct/NullableStruct or a nil-literal pairing, since `left == right`
            // requires identical tags and IsNilComparison below is the nil-literal path;
            // EqualDate's VM handler still nil-checks defensively (a date?-vs-date? pair
            // can hold nil at runtime even though both operands share the same tag).
            node.IsDateEquality = left == right
                && (left == GrobType.Struct || left == GrobType.NullableStruct)
                && IsDateStructPair(node);
            if (left == right || BothNumeric(left, right)) return GrobType.Bool;
            // A comparison against the nil literal is valid for any operand (§20:
            // `x == nil` resolves to bool). `x != nil` is the form flow-sensitive
            // narrowing keys off (§6); it stays valid for an already-narrowed value.
            if (IsNilComparison(left, right)) return GrobType.Bool;
            return EmitErrorAndReturn(ErrorCatalog.E0002,
                $"Operator '{OperatorSymbol(node.Operator)}' cannot be applied to types '{TypeName(left)}' and '{TypeName(right)}'.",
                node.Range);
        }

        // <, <=, >, >= require numeric (int/float, mixed ok), same-string operands, or a
        // date-vs-date pair (Sprint 9 Increment B, D-354 — LessDate/GreaterDate). Any other
        // Struct pairing (date vs. an unrelated struct, or a struct vs. a scalar) still
        // falls through to the E0002 below.
        if (BothNumeric(left, right) || (left == GrobType.String && right == GrobType.String) ||
                (left == GrobType.Struct && right == GrobType.Struct && IsDateStructPair(node))) {
            return GrobType.Bool;
        }

        return EmitErrorAndReturn(ErrorCatalog.E0002,
            $"Operator '{OperatorSymbol(node.Operator)}' cannot be applied to types '{TypeName(left)}' and '{TypeName(right)}'.",
            node.Range);
    }

    /// <summary>
    /// Reports whether both operands of a relational comparison (<c>&lt;</c>/<c>&lt;=</c>/
    /// <c>&gt;</c>/<c>&gt;=</c>) are nominally <c>date</c> — the gate that lets
    /// <see cref="Compiler"/>'s <c>ComparisonCategory</c> safely default any <c>Struct</c>
    /// category reaching its opcode-selection switch to <c>LessDate</c>/<c>GreaterDate</c>
    /// without re-deriving the struct name itself (Sprint 9 Increment B, D-354).
    /// </summary>
    private bool IsDateStructPair(BinaryExpr node) =>
        GetStructTypeName(node.Left) == DateLayout.TypeName && GetStructTypeName(node.Right) == DateLayout.TypeName;

    private GrobType ResolveLogical(BinaryExpr node, GrobType left, GrobType right) {
        if (left == GrobType.Bool && right == GrobType.Bool) return GrobType.Bool;
        string sym = node.Operator == BinaryOperator.And ? "&&" : "||";
        if (left != GrobType.Bool) {
            return EmitErrorAndReturn(ErrorCatalog.E0002,
                $"Operator '{sym}' cannot be applied to type '{TypeName(left)}'.", node.Left.Range);
        }
        return EmitErrorAndReturn(ErrorCatalog.E0002,
            $"Operator '{sym}' cannot be applied to type '{TypeName(right)}'.", node.Right.Range);
    }

    /// <summary>
    /// Resolves the type of a nil-coalescing expression <c>a ?? b</c>.
    /// <para>
    /// The <c>??</c> operator is eager (D-271): both operands are evaluated
    /// before the opcode runs — there is no short-circuit branching.
    /// </para>
    /// <para>Rules (Sprint 3 Increment D):</para>
    /// <list type="bullet">
    /// <item><description><c>T? ?? T  → T</c>  — left nullable, right non-nullable: result is the non-nullable element type.</description></item>
    /// <item><description><c>T? ?? T? → T?</c> — left nullable, right nullable: result stays nullable.</description></item>
    /// <item><description><c>T  ?? T  → T</c>  — left non-nullable (the ?? is a no-op at runtime): result is T.</description></item>
    /// </list>
    /// </summary>
    private GrobType ResolveNilCoalesce(BinaryExpr node, GrobType left, GrobType right) {
        // A nil literal on the left always yields the right operand's type —
        // the fallback always wins because nil ?? T ≡ T.
        if (left == GrobType.Nil) return right;

        // If the left side is nullable, the fallback (right) determines whether the
        // result is fully unwrapped or stays nullable.
        GrobType leftElem = GrobTypeHelpers.IsNullable(left)
            ? GrobTypeHelpers.ElementType(left)
            : left;

        // Right side must be the same base type or a nullable version of it.
        GrobType rightElem = GrobTypeHelpers.IsNullable(right)
            ? GrobTypeHelpers.ElementType(right)
            : right;

        if (leftElem != GrobType.Error && rightElem != GrobType.Error &&
            leftElem != GrobType.Unknown && rightElem != GrobType.Unknown &&
            leftElem != rightElem) {
            return EmitErrorAndReturn(ErrorCatalog.E0002,
                $"Operator '??' cannot be applied to types '{TypeName(left)}' and '{TypeName(right)}': element types '{TypeName(leftElem)}' and '{TypeName(rightElem)}' do not match.",
                node.Range);
        }

        if (leftElem == rightElem && MergeIdentityMismatch([node.Left, node.Right], leftElem) is string mismatch) {
            return EmitErrorAndReturn(ErrorCatalog.E0002,
                $"Operator '??' cannot be applied to types '{TypeName(left)}' and '{TypeName(right)}': {mismatch}.",
                node.Range);
        }

        // When both sides are Unknown (e.g. deferred member types), be permissive.
        if (leftElem == GrobType.Unknown || rightElem == GrobType.Unknown) return GrobType.Unknown;

        // If the right side is nullable the result stays nullable; otherwise it is non-nullable.
        return GrobTypeHelpers.IsNullable(right) ? left : leftElem;
    }

    /// <summary>
    /// Decides whether every adjacent pair (source order) of a structural merge's branch
    /// expressions agrees on the side-channel identity the merge result will carry
    /// forward, returning the mismatch clause for the <c>E0002</c> message on the first
    /// disagreeing pair, or <see langword="null"/> when every pair agrees.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The flat <see cref="GrobType"/> tag is identical for every map, every array, every
    /// function and every named struct regardless of value type, element type, signature or
    /// nominal identity — so a merge whose branches all agree on the flat tag can still
    /// disagree on what that tag actually denotes, and each side-channel helper
    /// (<see cref="ArrayDescriptorOf"/>, <see cref="MapDescriptorOf"/>,
    /// <see cref="ExpressionDescriptor"/>, <see cref="GetStructTypeName"/>) keeps only the
    /// FIRST non-null branch's descriptor — the identity a differently-typed later branch
    /// may actually supply at runtime. D-401 closed this for <c>map</c>'s <c>??</c>; the
    /// PR #189 review (Finding 4) found the same shape open on the other three <c>??</c>
    /// kinds; D-404 found it open again wherever a ternary or switch expression performs
    /// the identical N-branch merge (<see cref="VisitTernary"/>/<see cref="VisitSwitchExpr"/>),
    /// and generalised this two-operand check (originally <c>NilCoalesceIdentityMismatch</c>)
    /// to any branch count so both merge shapes share one implementation.
    /// </para>
    /// <para>
    /// Adjacent-pairwise comparison is sufficient — no need to check every combination:
    /// each predicate below is an equality-or-permissive relation (transitive when both
    /// sides resolve to a real descriptor, permissive whenever either side's descriptor is
    /// missing or <see cref="GrobType.Unknown"/>), so proving every consecutive pair agrees
    /// proves every pair agrees.
    /// </para>
    /// <para>
    /// Every caller reaches here only once the branches' flat <see cref="GrobType"/> is
    /// already known to agree — equal for <c>??</c>'s two operands (<see
    /// cref="ResolveNilCoalesce"/>'s own guard), or the single merged type <see
    /// cref="UnifyTernaryArms"/> already unified every arm to, for a ternary/switch — so
    /// <paramref name="elemType"/> is the one flat kind every pair is checked against; an
    /// <see cref="GrobType.Unknown"/>/<see cref="GrobType.Error"/> merge never reaches here
    /// (every caller excludes it before calling).
    /// </para>
    /// </remarks>
    private string? MergeIdentityMismatch(IReadOnlyList<Expression> branches, GrobType elemType) {
        // Combining function shapes is not transitive (D-448 Decision 7): two concrete arms
        // can each combine with an inferred arm between them and still conflict, so every
        // arm is folded into one shape rather than checked pair by pair.
        if (elemType == GrobType.Function) {
            return FunctionShapesCombine(branches) ? null : "function signatures do not match";
        }
        for (int i = 0; i < branches.Count - 1; i++) {
            if (BranchPairIdentityMismatch(branches[i], branches[i + 1], elemType) is string mismatch) {
                return mismatch;
            }
        }
        return null;
    }

    /// <summary>
    /// The single-pair predicate <see cref="MergeIdentityMismatch"/> applies to every
    /// adjacent branch pair — the original five-kind <c>??</c> identity switch
    /// (D-401–D-403), unchanged in substance, generalised to take its two operand
    /// expressions as parameters rather than reading them off a fixed <see
    /// cref="BinaryExpr"/>.
    /// </summary>
    private string? BranchPairIdentityMismatch(Expression left, Expression right, GrobType elemType) =>
        elemType switch {
            GrobType.Map when !MapValueAssignable(MapDescriptorOf(left), MapDescriptorOf(right)) =>
                "map value types do not match",
            GrobType.Array when !ArrayElementAssignable(ArrayDescriptorOf(left), ArrayDescriptorOf(right)) =>
                "array element types do not match",
            GrobType.Struct when !StructIdentitiesAgree(left, right) =>
                "named types do not match",
            // PR #189 follow-up review: the anonymous twin of the arm above. An
            // anonymous struct's identity is structural, but it is carried the same way —
            // AnonStructExpr.SynthesisedTypeName, which GetStructTypeName already reads —
            // so the same predicate decides both, and 'xs.first() ?? #{ y: 2 }' can no
            // longer type-check a field read against the left shape's field table alone.
            GrobType.AnonStruct when !StructIdentitiesAgree(left, right) =>
                "struct shapes do not match",
            _ => null,
        };

    /// <summary>
    /// True when every branch's tracked function shape combines into one (D-448 Decision 7:
    /// an inferred lambda's Unknown positions take another branch's types). A branch with no
    /// tracked shape has nothing to compare and is skipped — the permissive-on-missing shape
    /// <see cref="ArrayElementAssignable"/> and <see cref="MapValueAssignable"/> already use.
    /// </summary>
    private bool FunctionShapesCombine(IReadOnlyList<Expression> branches) {
        FunctionTypeDescriptor? combined = null;
        foreach (Expression branch in branches) {
            if (ExpressionDescriptor(branch) is not { } descriptor) continue;
            combined = combined is null ? descriptor : FunctionTypeDescriptor.Merge(combined, descriptor);
            if (combined is null) return false;
        }
        return true;
    }

    /// <summary>
    /// True when both operands resolve to the same struct identity, or when either side's is
    /// unresolved (an unregistered struct stays permissive). Serves the nominal
    /// (<see cref="GrobType.Struct"/>) and structural (<see cref="GrobType.AnonStruct"/>)
    /// cases alike: <see cref="GetStructTypeName"/> returns a declared type name for the
    /// former and <c>AnonStructExpr.SynthesisedTypeName</c> — which encodes the field
    /// shape — for the latter, so identity comparison is one string equality either way.
    /// </summary>
    private bool StructIdentitiesAgree(Expression left, Expression right) {
        string? leftName = GetStructTypeName(left);
        string? rightName = GetStructTypeName(right);
        return leftName is null || rightName is null || string.Equals(leftName, rightName, StringComparison.Ordinal);
    }

    // -----------------------------------------------------------------------
    // Grouping — transparent wrapper; result type is the inner expression's type.
    // -----------------------------------------------------------------------

    /// <inheritdoc/>
    public override GrobType VisitGrouping(GroupingExpr node) => Visit(node.Inner);

    // -----------------------------------------------------------------------
    // Deferred expressions (Sprint 5+) — visit children to keep identifier
    // resolution working even inside deferred constructs.
    // -----------------------------------------------------------------------

    /// <inheritdoc/>
    /// <remarks>
    /// Resolves the callee, then binds and validates the argument set through
    /// <see cref="CheckCall"/> under the D-113 calling convention — positionals,
    /// then named arguments into defaulted parameters, then defaults — raising the
    /// call-site diagnostics (E0008–E0011) and the arity/type diagnostics
    /// (E0003/E0004) on the bound set. Resolves to the function's declared return
    /// type. Built-in and unresolved callees stay permissive.
    /// </remarks>
    public override GrobType VisitCall(CallExpr node) {
        // D-381: one-shot, consumed immediately so it can never leak into a nested call
        // visited below (e.g. the inner call in print(foo())'s argument list).
        bool isStatementPositionCall = _isStatementPositionCall;
        _isStatementPositionCall = false;

        // Sprint 5C: array higher-order method calls (filter/select/sort/each).
        // The callee is a member access on an array receiver; we visit the target
        // directly (not the whole MemberAccessExpr) so we can branch on the receiver type
        // without a double-visit.
        if (node.Callee is MemberAccessExpr memberAccess) {
            return ResolveMemberAccessCall(node, memberAccess);
        }

        // D-381: marks this identifier as being visited in call-callee position, so
        // VisitIdentifier's print/exit-as-value rejection stays silent here — this method's
        // own checks below give the more specific arity/value-position diagnostic instead.
        _isCallCalleePosition = true;
        GrobType calleeType = Visit(node.Callee);
        _isCallCalleePosition = false;
        var callArgTypes = new GrobType[node.Arguments.Count];
        for (int i = 0; i < node.Arguments.Count; i++) {
            callArgTypes[i] = Visit(node.Arguments[i].Value);
        }

        // D-381: print/exit get their own arity/value-position validation, mirroring
        // input()'s shape below but adding the value-position check neither builtin's
        // permissive predecessor had — see CheckPrintExitCall.
        if (node.Callee is IdentifierExpr { Declaration: BuiltinDecl { BuiltinName: "print" or "exit" } } printExitCallee) {
            return CheckPrintExitCall(node, printExitCallee, callArgTypes, isStatementPositionCall);
        }

        // Sprint 8 Increment C: input() gets its own arity/type validation ahead of the
        // permissive built-in fallback below (D-342 — the one no-namespace native this
        // checker validates).
        if (node.Callee is IdentifierExpr { Declaration: BuiltinDecl { BuiltinName: "input" } }) {
            return CheckInputCall(node, callArgTypes);
        }

        // Only user-defined functions are checked positionally here — print/exit and
        // input are validated above, each with its own shape (D-381, Sprint 8 Increment
        // C). Every other callee is a function value (CheckFunctionValueCall).
        if (DirectCallee(node.Callee) is not FnDecl fn) {
            return CheckFunctionValueCall(node, calleeType, callArgTypes);
        }

        node.ResolvedFunction = fn;
        CheckCall(node, fn, callArgTypes);
        // Resolve the declared return type with its structural descriptor so a call that
        // returns a function type (makeCounter(): fn(): int) flows its descriptor to the
        // binding annotation via _callResultDescriptors (D-326; Fix I). ResolveSignatureType
        // additionally recognises a struct-typed return (Sprint 6 close) and flows the
        // declared name via _callResultStructNames so `box := makeBox()` resolves field
        // access the same way a direct struct-construction initialiser already does.
        (GrobType resultKind, string? resultStructName, FunctionTypeDescriptor? resultDesc, ArrayTypeDescriptor? resultArrayDesc, MapTypeDescriptor? resultMapDesc) =
            ResolveSignatureType(fn.ReturnType);
        if (resultDesc is not null) _callResultDescriptors[node] = resultDesc;
        if (resultStructName is not null) _callResultStructNames[node] = resultStructName;
        if (resultArrayDesc is not null) _callResultArrayDescriptors[node] = resultArrayDesc;
        if (resultMapDesc is not null) _callResultMapDescriptors[node] = resultMapDesc;
        node.ResolvedReturnType = resultKind;
        return resultKind;
    }

    /// <summary>
    /// The function a call names directly, or <see langword="null"/> when its callee is
    /// anything else. A parameter's identifier also resolves to the owning
    /// <see cref="FnDecl"/> (a parameter has no declaration node of its own), so a callee
    /// whose symbol is a parameter is a call through a function value, not a call to the
    /// enclosing function.
    /// </summary>
    private FnDecl? DirectCallee(Expression callee) =>
        callee is IdentifierExpr { Declaration: FnDecl fn } id && LookupSymbol(id.Name) is not { IsParameter: true }
            ? fn
            : null;

    /// <summary>
    /// Checks a call whose callee is a function value rather than a declared function. A
    /// callee of known non-function type cannot be called (E0017, D-448) and would
    /// otherwise fault in the VM. A callee already in error makes the call
    /// <see cref="GrobType.Error"/>, so nothing that uses its result reports the same root
    /// cause again. A callee of nullable function type may be nil, so a call through it is
    /// E0101 unless it is a <c>?.</c> member access, whose result is then nullable too
    /// (D-449). A function value names no parameters (D-326), so a named argument is
    /// refused (D-447 Decision 2). A callee
    /// whose function type the checker tracks (D-362), including a struct field declared
    /// with one (D-448), has its arguments checked against that type and resolves its
    /// return type, so GetExprType can pick the right typed opcode when the call is an
    /// arithmetic operand, as does an element of an array or a value of a map whose
    /// function type the collection records (D-463). Any other callee, such as a named
    /// function held in a binding, is unchecked (R-57) and resolves to
    /// <see cref="GrobType.Unknown"/>.
    /// </summary>
    private GrobType CheckFunctionValueCall(CallExpr node, GrobType calleeType, GrobType[] argTypes) {
        if (calleeType == GrobType.Error) {
            return GrobType.Error;
        }
        if (calleeType is not (GrobType.Function or GrobType.NullableFunction or GrobType.Unknown)) {
            return EmitErrorAndReturn(ErrorCatalog.E0017,
                $"{NotCallableSubject(node.Callee)} has type '{TypeName(calleeType)}', which is not a function, so it cannot be called.",
                node.Callee.Range);
        }
        bool mayBeNil = calleeType == GrobType.NullableFunction;
        bool optionalCall = node.Callee is MemberAccessExpr { IsOptional: true };
        if (mayBeNil && !optionalCall) {
            EmitError(ErrorCatalog.E0101, MayBeNilMessage(node.Callee), node.Callee.Range);
        }
        bool namesRefused = RejectNamedFunctionValueArgs(node);
        FunctionTypeDescriptor? calleeDescriptor = ExpressionDescriptor(node.Callee);
        if (calleeDescriptor is not null && !namesRefused) {
            CheckFunctionValueArguments(node, calleeDescriptor, argTypes);
        }
        if (mayBeNil && !optionalCall) {
            return GrobType.Error;
        }
        if (calleeDescriptor is null) {
            return GrobType.Unknown;
        }
        if (calleeDescriptor.ReturnDescriptor is { } returnDescriptor) {
            _callResultDescriptors[node] = returnDescriptor;
        }
        // D-463: a struct or array return carries its identity to the call's result, so a
        // field read on it resolves and an element read out of it has its type, as a direct
        // call's result does.
        if (calleeDescriptor.ReturnIdentity?.NamedTypeName is { } returnStructName) {
            _callResultStructNames[node] = returnStructName;
        }
        if (calleeDescriptor.ReturnIdentity?.ArrayDescriptor is { } returnArrayDescriptor) {
            _callResultArrayDescriptors[node] = returnArrayDescriptor;
        }
        // D-464: and a map return carries its value type, so an argument, an assignment or
        // an annotation given the result is compared by it.
        if (calleeDescriptor.ReturnIdentity?.MapDescriptor is { } returnMapDescriptor) {
            _callResultMapDescriptors[node] = returnMapDescriptor;
        }
        // '?.' gives nil when the field holds nil, so the call's result may be nil too.
        GrobType returnType = mayBeNil
            ? GrobTypeHelpers.ToNullable(calleeDescriptor.ReturnType)
            : calleeDescriptor.ReturnType;
        node.ResolvedReturnType = returnType;
        return returnType;
    }

    /// <summary>
    /// The E0101 message for a call through a value of nullable function type (D-449),
    /// naming the remedy that fits the callee: a binding or parameter can be narrowed by a
    /// nil check, a struct field can be called with <c>?.</c> and any value can be
    /// unwrapped with <c>??</c>.
    /// </summary>
    private static string MayBeNilMessage(Expression callee) => callee switch {
        IdentifierExpr id =>
            $"'{id.Name}' may be nil, so it cannot be called. Check it with 'if ({id.Name} != nil)' or unwrap it with '??' first.",
        MemberAccessExpr member =>
            $"Field '{member.Member}' may be nil, so it cannot be called. Call it with '?.' or unwrap it with '??' first.",
        _ => "The called value may be nil, so it cannot be called. Unwrap it with '??' first.",
    };

    /// <summary>
    /// The name a function-value callee goes by in a diagnostic: a binding's or
    /// parameter's name, or a struct field's member name. <see langword="null"/> for any
    /// other callee, such as a call result.
    /// </summary>
    private static string? FunctionValueName(Expression callee) => callee switch {
        IdentifierExpr id => id.Name,
        MemberAccessExpr member => member.Member,
        _ => null,
    };

    /// <summary>
    /// The subject of an E0017 message: <c>'n'</c> for a binding or parameter,
    /// <c>Field 'count'</c> for a struct field and <c>The called value</c> otherwise.
    /// </summary>
    private static string NotCallableSubject(Expression callee) => callee switch {
        IdentifierExpr id => $"'{id.Name}'",
        MemberAccessExpr member => $"Field '{member.Member}'",
        _ => "The called value",
    };

    /// <summary>
    /// Reports E0011 at each named argument of a call through a function value and
    /// returns whether there was one. A function type carries no parameter names (D-326),
    /// so a name has nothing to bind against and would otherwise be dropped, passing the
    /// value in source order.
    /// </summary>
    private bool RejectNamedFunctionValueArgs(CallExpr node) =>
        RefuseNamedArguments(node, "A function value does not accept named arguments; pass them positionally.");

    /// <summary>
    /// Refuses named arguments on a callee that records no parameter names (D-447 Decision
    /// 2): <see cref="ErrorCatalog.E0011"/> with <paramref name="message"/> at each named
    /// argument. A name would otherwise be dropped and its value passed in source order, so
    /// a reordered pair such as <c>xs.insert(value: 9, index: 0)</c> would compile and run
    /// swapped (R-20). Returns <see langword="true"/> when there was one, so the caller
    /// suppresses the arity and type checks (one diagnostic per root cause).
    /// </summary>
    private bool RefuseNamedArguments(CallExpr node, string message) {
        bool refused = false;
        foreach (CallArgument arg in node.Arguments.Where(a => a.Name is not null)) {
            EmitError(ErrorCatalog.E0011, message, arg.Range);
            refused = true;
        }
        return refused;
    }

    /// <summary>
    /// <see cref="RefuseNamedArguments"/> for a callee known by a bare name: an array or map
    /// method, <c>print</c>, <c>exit</c> or a member of a receiver with nothing to bind
    /// against.
    /// </summary>
    private bool RefuseNamedArgumentsTo(CallExpr node, string callee) =>
        // The common call has no name, and this runs for every print and array method call:
        // build the message only for the call that needs it, so compiling allocates nothing
        // extra for one that does not (R-24's compile allocation gate).
        HasNamedArgument(node) &&
        RefuseNamedArguments(node, $"'{callee}' does not accept named arguments; pass them positionally.");

    private static bool HasNamedArgument(CallExpr node) {
        for (int i = 0; i < node.Arguments.Count; i++) {
            if (node.Arguments[i].Name is not null) return true;
        }
        return false;
    }

    /// <summary>
    /// Checks a function value's arguments against its function type: the count (E0003),
    /// then each argument's type (E0004), descending into a function-typed parameter's
    /// shape. A function type has no defaults, so the count must match exactly. An
    /// <see cref="GrobType.Unknown"/> on either side is permissive, and an argument that
    /// already errored is not reported again. An array parameter's element type, a map
    /// parameter's value type and a struct parameter's name are compared too, since the
    /// function type records them (D-463).
    /// </summary>
    private void CheckFunctionValueArguments(CallExpr node, FunctionTypeDescriptor descriptor, GrobType[] argTypes) {
        string? calleeName = FunctionValueName(node.Callee);
        int paramCount = descriptor.ParameterTypes.Count;
        if (argTypes.Length != paramCount) {
            string subject = calleeName is null ? "The function value" : $"Function value '{calleeName}'";
            string suppliedVerb = argTypes.Length == 1 ? "was" : "were";
            EmitError(ErrorCatalog.E0003,
                $"{subject} expects {paramCount} {Plural(paramCount, ArgumentNoun)}, but {argTypes.Length} {suppliedVerb} supplied.",
                node.Range);
            return;
        }
        string callee = calleeName is null ? "the function value" : $"function value '{calleeName}'";
        bool[]? widen = null;
        for (int i = 0; i < paramCount; i++) {
            GrobType paramType = descriptor.ParameterTypes[i];
            GrobType argType = argTypes[i];
            if (paramType == GrobType.Unknown || argType is GrobType.Unknown or GrobType.Error) continue;

            Expression argExpr = node.Arguments[i].Value;
            if (!IsFunctionValueArgumentCompatible(argType, argExpr, descriptor, i)) {
                EmitError(ErrorCatalog.E0004,
                    $"Argument {i + 1} to {callee} has type '{TypeName(argType)}', which is not assignable to parameter type '{TypeName(paramType)}'.",
                    argExpr.Range);
            }
            if (Widens(argType, paramType)) {
                widen ??= new bool[paramCount];
                widen[i] = true;
            }
        }
        RecordArgumentWidening(node, widen);
    }

    /// <summary>
    /// Whether one argument of a call through a function value fits the parameter at
    /// <paramref name="index"/>: its kind, with a function-typed parameter's shape, then an
    /// array parameter's element type, a map parameter's value type and a struct parameter's
    /// name, which the function type records (D-463). A direct call checks the same
    /// (<see cref="CheckBoundArgumentType"/>, D-464).
    /// </summary>
    private bool IsFunctionValueArgumentCompatible(
            GrobType argType, Expression argExpr, FunctionTypeDescriptor descriptor, int index) {
        GrobType paramType = descriptor.ParameterTypes[index];
        FunctionTypeDescriptor? paramShape = descriptor.ParameterDescriptorAt(index);
        if (!TypesAreAssignable(argType, paramType, DescriptorAtSite(argExpr, paramShape), paramShape)) {
            return false;
        }
        PositionIdentity? identity = descriptor.ParameterIdentityAt(index);
        return CollectionIdentityAssignable(paramType, identity?.ArrayDescriptor, identity?.MapDescriptor, argExpr) &&
            !IsStructNominalMismatch(paramType, identity?.NamedTypeName, argExpr);
    }

    /// <summary>
    /// Visits an expression whose result is implicitly discarded, or is a lambda's own
    /// implicit return (D-276) — the class of position print/exit (D-381) may legally
    /// appear in beyond a literal bare statement. Shared by <see
    /// cref="TypeChecker.VisitExpressionStmt"/> and the lambda expression-body/
    /// block-final-statement shapes below, so <c>xs.each(x => print(x))</c> — the
    /// load-bearing existing idiom, proven by the pre-existing integration-test suite —
    /// is not newly rejected: the lambda's own return value is never surfaced to user
    /// code by a void-consuming higher-order method like <c>each</c>, exactly like a bare
    /// statement's discarded result.
    /// </summary>
    private GrobType VisitStatementPositionExpression(Expression expr) {
        _isStatementPositionCall = expr is CallExpr { Callee: IdentifierExpr };
        GrobType result = Visit(expr);
        _isStatementPositionCall = false;
        return result;
    }

    /// <summary>
    /// Resolves a call whose callee is a member access — a namespace-qualified native
    /// (<c>math.sqrt(...)</c>, D-342), an array higher-order method (Sprint 5C), a
    /// <c>guid</c> instance method (Sprint 8 Increment D), or an unresolved member (stays
    /// permissive). Extracted from <see cref="VisitCall"/> to keep its cognitive
    /// complexity under the analyser bar.
    /// </summary>
    private GrobType ResolveMemberAccessCall(CallExpr node, MemberAccessExpr memberAccess) {
        // Sprint 8 Increment E: the chained form '<expr>.formatAs.table(...)' — checked
        // before the namespace-receiver peek below (mutually exclusive by AST shape: the
        // function form 'formatAs.table(...)' has an IdentifierExpr callee target, which
        // TryDetectFormatAsChainReceiver's MemberAccessExpr pattern never matches). Handles
        // both the valid-method and unknown-method cases itself, so neither
        // memberAccess.Target (the inner '.formatAs' node) nor the outer node is ever
        // separately visited via the generic fall-through below — avoiding a duplicate
        // bare-access diagnostic on the inner node.
        if (TryDetectFormatAsChainReceiver(memberAccess, out Expression formatAsReceiver)) {
            return ResolveFormatAsCall(node, memberAccess.Member, memberAccess.Range, formatAsReceiver, node.Arguments);
        }

        // Precedence (D-342): a namespace receiver (math.sqrt(...)) is resolved by
        // peeking at the receiver — never visiting it, which would emit E1004 on the
        // namespace itself — BEFORE the array higher-order-method arm and the generic
        // fallback below.
        if (TryAnnotateNamespaceReceiver(memberAccess.Target, out string namespaceName)) {
            return ResolveNamespaceMemberCall(node, memberAccess, namespaceName);
        }

        GrobType receiverType = Visit(memberAccess.Target);
        // Visit argument values to satisfy §3.1.1 on any identifiers inside them —
        // unconditionally, even when the receiver itself already errored below: an
        // argument's own mistake is a separate root cause and must still surface.
        IReadOnlyList<FunctionSignature>? namedMethodSignatures = NamedMethodSignatures(memberAccess, receiverType);
        var argTypes = new GrobType[node.Arguments.Count];
        for (int i = 0; i < node.Arguments.Count; i++) {
            // A lambda passed by name can never bind to a function-shaped parameter, which
            // cannot carry a default and so cannot be named (D-113): it takes no shape.
            IReadOnlyList<FunctionSignature>? shapes = node.Arguments[i].Name is null ? namedMethodSignatures : null;
            argTypes[i] = VisitMethodArgument(node.Arguments[i].Value, shapes, argTypes, i);
        }

        // D-408: cascade suppression mirroring VisitMemberAccess's identical Error
        // arm — if the receiver already errored (an undefined identifier, a broken
        // prior expression), returning Unknown here would let the one root cause
        // masquerade as a fresh mistake at the call's consumption sites (return,
        // throw, a typed ':=', a typed call argument), none of which excuse Unknown
        // the way every one of them excuses Error (D-300's universal-assignability
        // design). Returning Error instead routes through those existing == Error
        // checks and collapses the cascade back to the one diagnostic already
        // raised for the receiver — it does not swallow a genuinely separate
        // mistake elsewhere in the same call (e.g. a second, unrelated argument),
        // since Error's suppression is scoped to this node's own type, not
        // propagated outward.
        if (receiverType == GrobType.Error) return GrobType.Error;

        // D-402: a nullable receiver dispatches once, generically — mirroring
        // VisitMemberAccess's identical IsNullable guard rather than a parallel check.
        // Every dispatch arm below (array/map/primitive/struct) matches only the exact
        // non-nullable GrobType tag, so without this guard a nullable receiver falls
        // through all of them to the permissive Unknown fallback regardless of '.'/'?.'
        // (D-401's finding). Subsumes the former NullableStruct-only bespoke guard, which
        // covered registered named types (guid/date) only and produced a named-type-
        // specific message; this guard is deliberately generic instead, matching
        // VisitMemberAccess's existing property-access wording exactly.
        if (GrobTypeHelpers.IsNullable(receiverType)) {
            return ResolveNullableMemberAccessCall(node, memberAccess, argTypes, receiverType);
        }

        return DispatchMemberAccessCall(node, memberAccess, argTypes, receiverType);
    }

    /// <summary>
    /// Every signature of the named-type method <paramref name="memberAccess"/> calls, or
    /// <see langword="null"/> when the receiver is not a catalogue named type or the member
    /// is not one of its methods (D-443). Read before the arguments are visited, so a lambda
    /// argument can take the parameter types the method expects. A nullable receiver is
    /// read through its underlying type, as an optional chain resolves it.
    /// </summary>
    private IReadOnlyList<FunctionSignature>? NamedMethodSignatures(MemberAccessExpr memberAccess, GrobType receiverType) {
        GrobType underlying = GrobTypeHelpers.IsNullable(receiverType) ? GrobTypeHelpers.ElementType(receiverType) : receiverType;
        if (underlying != GrobType.Struct ||
                GetStructTypeName(memberAccess.Target) is not string typeName ||
                !_catalogue.TryGetNamedType(typeName, out NamedTypeSurface? namedType) ||
                !namedType.Methods.TryGetValue(memberAccess.Member, out NamedTypeMethodBinding? method)) {
            return null;
        }
        return method.Signatures;
    }

    /// <summary>
    /// Visits one method argument. A lambda at a position where exactly one of the
    /// <paramref name="signatures"/> still viable expects a function takes that shape's
    /// parameter types (D-443); every other argument is visited as before.
    /// <paramref name="argTypes"/> holds the types of the arguments before
    /// <paramref name="index"/>.
    /// </summary>
    private GrobType VisitMethodArgument(
            Expression argument, IReadOnlyList<FunctionSignature>? signatures, GrobType[] argTypes, int index) {
        if (Ungrouped(argument) is LambdaExpr && signatures is not null && ShapeAt(signatures, argTypes, index) is { } shape) {
            _pendingLambdaShape = shape;
        }
        return Visit(argument);
    }

    /// <summary>The expression inside any enclosing brackets.</summary>
    private static Expression Ungrouped(Expression expr) {
        while (expr is GroupingExpr grouping) expr = grouping.Inner;
        return expr;
    }

    /// <summary>
    /// The function shape expected at <paramref name="index"/> by the signatures that admit
    /// the call's argument count and fit, by function, the arguments before it, when exactly
    /// one distinct shape is expected there; otherwise <see langword="null"/>.
    /// </summary>
    private static SignatureType.FunctionShape? ShapeAt(
            IReadOnlyList<FunctionSignature> signatures, GrobType[] argTypes, int index) {
        SignatureType.FunctionShape[] shapes = [.. signatures
            .Where(s => FitsByFunction(s, argTypes, index))
            .Select(s => s.Parameters[index].Type)
            .OfType<SignatureType.FunctionShape>()
            .Distinct()];
        return shapes.Length == 1 ? shapes[0] : null;
    }

    /// <summary>
    /// Resolves a method call whose receiver is nullable (D-402). Non-optional '.' is
    /// always E0101, matching <see cref="VisitMemberAccess"/>'s identical property-access
    /// guard. '?.' resolves the call against the underlying non-nullable type — reusing
    /// <see cref="DispatchMemberAccessCall"/>'s array/map/primitive/struct arms unchanged
    /// rather than a parallel mechanism — and widens a successful result to its nullable
    /// form via <see cref="GrobTypeHelpers.ToNullable"/>; an <see cref="GrobType.Unknown"/>
    /// or <see cref="GrobType.Error"/> result passes through unchanged, preserving the
    /// existing permissive fallback for anything genuinely unresolvable.
    /// </summary>
    private GrobType ResolveNullableMemberAccessCall(
            CallExpr node, MemberAccessExpr memberAccess, GrobType[] argTypes, GrobType receiverType) {
        if (!memberAccess.IsOptional) {
            return EmitErrorAndReturn(ErrorCatalog.E0101,
                $"Member access via '.' on nullable type '{TypeName(receiverType)}' may dereference nil. Use '?.' to chain or '??' to unwrap first.",
                memberAccess.Range);
        }

        GrobType underlyingType = GrobTypeHelpers.ElementType(receiverType);
        GrobType underlyingResult = DispatchMemberAccessCall(node, memberAccess, argTypes, underlyingType);

        // D-470 (R-66): ResolvedPrimitiveNativeName, which ValidatePrimitiveMemberCall set
        // above from the underlying non-nullable primitive type, stays on the node. A
        // primitive method is compile-time sugar for a qualified native (D-066) and the VM
        // has no primitive arm for GetProperty, so the compiler emits the rewrite wrapped
        // in an IsNil guard (EmitPrimitiveMemberCall). Earlier (D-400) the name was
        // cleared here, which sent a non-nil nullable primitive to GetProperty and faulted
        // the VM.

        if (underlyingResult is GrobType.Unknown or GrobType.Error) return underlyingResult;

        GrobType widened = GrobTypeHelpers.ToNullable(underlyingResult);
        node.ResolvedReturnType = widened;
        return widened;
    }

    /// <summary>
    /// Dispatches a method call to its receiver-kind-specific validator — array, map,
    /// primitive (D-066) or registered-named-type (D-356) — or the permissive
    /// <see cref="GrobType.Unknown"/> fallback for anything else. Extracted from
    /// <see cref="ResolveMemberAccessCall"/> so <see cref="ResolveNullableMemberAccessCall"/>
    /// can reuse the identical dispatch against a receiver's underlying non-nullable type
    /// (D-402) without duplicating it. <paramref name="receiverType"/> is always
    /// non-nullable by the time this runs — the caller guarantees it.
    /// </summary>
    private GrobType DispatchMemberAccessCall(
            CallExpr node, MemberAccessExpr memberAccess, GrobType[] argTypes, GrobType receiverType) {
        // D-380: dispatches unconditionally on receiver type, not gated on a recognised
        // name — ValidateArrayMethodCall's/ValidateMapMethodCall's own switch raises E1002
        // for an unrecognised name, mirroring how every other arm below resolves its own
        // unrecognised-member diagnostic rather than relying on a name allow-list upstream.
        if (receiverType == GrobType.Array) {
            return ValidateArrayMethodCall(node, memberAccess, argTypes);
        }

        // Sprint 9 Increment C0b-2a (D-377): the map method-family members — get/contains.
        if (receiverType == GrobType.Map) {
            return ValidateMapMethodCall(node, memberAccess, argTypes);
        }

        // D-066: primitive instance-method dispatch (string first) — compile-time sugar,
        // rewritten to a qualified native call rather than a runtime GetProperty/Bind
        // (primitives are never GrobValueKind.Struct, so the named-type shape below
        // does not apply). Checked ahead of the Struct-only arms since they never overlap.
        if (_catalogue.TryGetPrimitiveMembers(receiverType, out PrimitiveMemberSurface? primitiveSurface)) {
            return ValidatePrimitiveMemberCall(node, memberAccess, argTypes, primitiveSurface);
        }

        // D-356/D-426: instance methods on a named type the catalogue holds (guid, date,
        // ...) — mirrors the array higher-order-method arm above, since a named type has
        // no UserTypeInfo/declared fields for ResolveStructFieldAccess to consult (it is
        // never constructed via '{ }' braces).
        if (receiverType == GrobType.Struct && GetStructTypeName(memberAccess.Target) is string namedTypeName &&
                _catalogue.TryGetNamedType(namedTypeName, out NamedTypeSurface? namedType)) {
            return ValidateNamedTypeMethodCall(node, memberAccess, argTypes, namedType);
        }

        // D-408: an ordinary user 'type' struct or an anonymous struct (#{ }) has no
        // method surface in v1 (D-043/D-080) — but a call through a genuinely declared
        // field whose value is callable (box.callback(), a function-typed field) is a
        // call through a function value. Reusing ResolveStructFieldAccess's own
        // field-lookup-by-name semantics (rather than a blanket "any call on a
        // Struct/AnonStruct receiver is E1002") is what tells the two cases apart: a name
        // that names no field at all is E1002 — mirroring the property path's
        // unrecognised-field diagnostic instead of falling through to the generic Unknown
        // fallback below and crashing the VM at emission.
        if (receiverType is GrobType.Struct or GrobType.AnonStruct) {
            // A call that names a field is checked as a call through the field's value
            // (D-448): a non-function field is E0017, a named argument has nothing to bind
            // to (D-326, D-447 Decision 2) and a declared function type checks the
            // arguments. A call that names no field has already failed with E1002 and is
            // not reported twice.
            return CheckFunctionValueCall(node, ResolveStructFieldAccess(memberAccess), argTypes);
        }

        // R-67 (D-471): a function value is a receiver of known type with no member
        // surface, so any member on it is E1002. Ahead of the permissive fall-through
        // below, and so ahead of its named-argument refusal: a name has nothing to bind
        // to on a member that does not exist, and reporting E0011 as well would be a
        // second diagnostic for the one root cause.
        if (receiverType == GrobType.Function) {
            return ReportFunctionValueHasNoMember(memberAccess);
        }

        // A receiver with no checked member surface, such as a lambda parameter with no
        // shape, has no signature to bind a name against: refuse it (Chris's ruling S3).
        RefuseNamedArgumentsTo(node, memberAccess.Member);
        return GrobType.Unknown;
    }

    /// <summary>
    /// Reports E1002 for a member, read, called or assigned, on a function value
    /// (R-67, D-471). The type registry records function types as memberless, so every
    /// member name is undefined. Shared by the call and property dispatch so the two
    /// word the diagnostic alike; like every other E1002 site, the range is the member
    /// access's, which starts at the receiver.
    /// </summary>
    private GrobType ReportFunctionValueHasNoMember(MemberAccessExpr memberAccess) =>
        EmitErrorAndReturn(ErrorCatalog.E1002,
            $"Type '{TypeName(GrobType.Function)}' has no member '{memberAccess.Member}'. A function value has no properties or methods.",
            memberAccess.Range);

    /// <summary>
    /// Validates an array method call and returns the result type. <c>filter</c>/
    /// <c>select</c>/<c>sort</c>/<c>each</c> are the pre-existing higher-order members,
    /// unchanged. <c>first</c>/<c>last</c>/<c>contains</c> (Sprint 9 Increment C0a-1,
    /// D-371) are not higher-order — no function argument — so their signatures are
    /// generic in the receiver's element type (D-351) rather than a lambda's inferred
    /// return type, resolved via <see cref="ValidateArrayFirstLastCall"/>/
    /// <see cref="ValidateArrayContainsCall"/>. <c>append</c>/<c>insert</c>/<c>remove</c>/
    /// <c>clear</c> (Sprint 9 Increment C0a-2, D-373) are the in-place-mutating members,
    /// resolved via <see cref="ValidateArrayMutatingMethodCall"/>. Emits E0004 when a
    /// <c>filter</c> predicate's inferred return type is known to be non-bool (neither
    /// <see cref="GrobType.Unknown"/> nor <see cref="GrobType.Error"/> — those are
    /// permissive).
    /// </summary>
    private GrobType ValidateArrayMethodCall(
            CallExpr node, MemberAccessExpr memberAccess, GrobType[] argTypes) {
        switch (memberAccess.Member) {
            case "filter": {
                    // A refused name binds to nothing, so a named first argument is not
                    // judged as the predicate. A positional one still is: its return type
                    // is a second root cause, independent of the refused name.
                    RefuseNamedArgumentsTo(node, memberAccess.Member);
                    // First argument, when positional, must be a predicate returning bool.
                    if (node.Arguments.Count >= 1 &&
                        node.Arguments[0].Name is null &&
                        node.Arguments[0].Value is LambdaExpr lambdaPred &&
                        _lambdaReturnTypes.TryGetValue(lambdaPred, out GrobType bodyType) &&
                        bodyType != GrobType.Unknown && bodyType != GrobType.Error &&
                        bodyType != GrobType.Bool) {
                        EmitError(ErrorCatalog.E0004,
                            $"'filter' predicate must return 'bool'; found '{TypeName(bodyType)}'.",
                            node.Arguments[0].Value.Range);
                    }
                    return GrobType.Array;
                }
            case "select":
                RefuseNamedArgumentsTo(node, memberAccess.Member);
                return GrobType.Array;
            case "sort":
                return ValidateArraySortCall(node, memberAccess, argTypes);
            case "each":
                RefuseNamedArgumentsTo(node, memberAccess.Member);
                node.IsVoidReturn = true;
                return GrobType.Unknown; // void
            case "first":
            case "last":
                return ValidateArrayFirstLastCall(node, memberAccess);
            case "contains":
                return ValidateArrayContainsCall(node, memberAccess, argTypes);
            case "append":
            case "insert":
            case "remove":
            case "clear":
                return ValidateArrayMutatingMethodCall(node, memberAccess, argTypes);
            default:
                return EmitErrorAndReturn(ErrorCatalog.E1002,
                    $"Type 'T[]' has no member '{memberAccess.Member}'.", memberAccess.Range);
        }
    }

    /// <summary>
    /// Validates a <c>sort(fn, descending = false)</c> call, the one array method that binds
    /// a name (Chris's ruling S2): <c>descending</c> is bound on the shared
    /// <see cref="ArgumentBinder"/> through <see cref="ArraySortParameters"/>, so naming it,
    /// naming it twice, an unknown name and a positional after a named one are E0008 to
    /// E0011 as for any callee. <c>fn</c> is required, so a call that leaves it unbound or
    /// passes more than two arguments is E0003, and a supplied <c>descending</c> must be
    /// <c>bool</c> (E0004). The flag can only follow a positional <c>fn</c>, so a clean
    /// call is already in parameter order: <c>sort</c> binds for its diagnostics and gets
    /// no <see cref="CallExpr.ResolvedBinding"/>, and its bytes are what they were.
    /// </summary>
    private GrobType ValidateArraySortCall(CallExpr node, MemberAccessExpr memberAccess, GrobType[] argTypes) {
        var parameters = new ArraySortParameters();
        ArgumentBinding binding = ArgumentBinder.Bind(node.Arguments, parameters);
        BindingWording callee = BindingWording.ForNative(memberAccess.Member);
        if (ReportBindingProblems(node, binding, callee)) return GrobType.Array;
        if (binding.MissingRequired) {
            EmitMissingRequiredError(node, callee, parameters, binding);
            return GrobType.Array;
        }
        if (binding.TooManyPositionals) {
            EmitMemberArityError(node, memberAccess, argTypes.Length, requiredCount: 1, fullArity: 2);
            return GrobType.Array;
        }

        int descending = binding.SlotArgument[1];
        if (descending != ArgumentBinder.Unbound && argTypes[descending] is not (GrobType.Bool or GrobType.Unknown or GrobType.Error)) {
            EmitError(ErrorCatalog.E0004,
                $"'sort' second argument ('descending') must be 'bool'; found '{TypeName(argTypes[descending])}'.",
                node.Arguments[descending].Value.Range);
        }
        return GrobType.Array;
    }

    /// <summary>
    /// Validates a <c>first()</c>/<c>last()</c> call and resolves its <c>T?</c> return
    /// type from the receiver's <see cref="ArrayTypeDescriptor"/> (D-351) — mirroring
    /// <see cref="VisitIndex"/>'s <c>ArrayDescriptorOf(node.Target)?.ElementKind</c>
    /// derivation, not <c>select</c>'s untracked-element precedent (no descriptor is
    /// threaded through <c>select</c>/<c>filter</c>/<c>sort</c>/<c>each</c> today, so
    /// they are not the shape to copy). A receiver whose descriptor is unavailable (an
    /// untyped or externally-sourced array) stays permissive at
    /// <see cref="GrobType.Unknown"/>, matching every other missing-descriptor
    /// fallback in this file. When the element itself is a named struct, a nested array or
    /// a function (D-463), its name, nested descriptor or shape is threaded through
    /// <c>_callResultStructNames</c>/<c>_callResultArrayDescriptors</c>/<c>_callResultDescriptors</c>
    /// — the same side channels
    /// <see cref="ValidatePrimitiveMemberCall"/> already populates for <c>split()</c> —
    /// so a chained access on the result (<c>arr.first()?.year</c>) resolves further
    /// rather than regressing to <see cref="GrobType.Unknown"/>.
    /// </summary>
    private GrobType ValidateArrayFirstLastCall(CallExpr node, MemberAccessExpr memberAccess) {
        ArrayTypeDescriptor? descriptor = ArrayDescriptorOf(memberAccess.Target);
        GrobType resultType = GrobTypeHelpers.ToNullable(descriptor?.ElementKind ?? GrobType.Unknown);
        // first()/last() take no argument; reject any supplied arg (E0003) through the same
        // shared gate contains()/the named-type/primitive paths use — the bound VM natives
        // declare arity 0 and would otherwise silently discard it.
        if (!MemberArgCountMatches(node, memberAccess, node.Arguments.Count, 0)) {
            node.ResolvedReturnType = resultType;
            return resultType;
        }
        if (descriptor?.ElementNamedTypeName is string elementNamedTypeName) {
            _callResultStructNames[node] = elementNamedTypeName;
        }
        if (descriptor?.ElementArrayDescriptor is ArrayTypeDescriptor elementArrayDescriptor) {
            _callResultArrayDescriptors[node] = elementArrayDescriptor;
        }
        if (descriptor?.ElementFunctionDescriptor is FunctionTypeDescriptor elementFunctionDescriptor) {
            _callResultDescriptors[node] = elementFunctionDescriptor;
        }
        node.ResolvedReturnType = resultType;
        return resultType;
    }

    /// <summary>
    /// Validates a <c>contains(v: T)</c> call: exactly one argument (E0003, via the
    /// same shared <see cref="MemberArgCountMatches"/> gate the named-type/primitive
    /// member paths already use), whose type must match the receiver's element type
    /// (D-351, <see cref="ArrayTypeDescriptor"/>) — a mismatch is E0004, the existing
    /// argument-type-mismatch code, never a new one. The match is nominal, not merely the
    /// flat <see cref="GrobType"/> tag: a named-struct element (date/guid, D-303) checks
    /// the argument's struct name via <see cref="IsStructNominalMismatch"/>, and a nested-
    /// array element (int[][]) checks descriptor identity via <see cref="ArrayElementAssignable"/>,
    /// mirroring the typed-function-argument checks. A receiver whose descriptor is
    /// unavailable stays permissive (no argument-type check runs). Always resolves to
    /// <see cref="GrobType.Bool"/>.
    /// </summary>
    private GrobType ValidateArrayContainsCall(
            CallExpr node, MemberAccessExpr memberAccess, GrobType[] argTypes) {
        node.ResolvedReturnType = GrobType.Bool;
        if (!MemberArgCountMatches(node, memberAccess, argTypes.Length, 1)) {
            return GrobType.Bool;
        }
        ArrayTypeDescriptor? descriptor = ArrayDescriptorOf(memberAccess.Target);
        CheckArrayElementArgument(memberAccess, argTypes[0], node.Arguments[0].Value, descriptor);
        RecordWideningAt(node, 0, argTypes[0], descriptor?.ElementKind);
        return GrobType.Bool;
    }

    /// <summary>
    /// Checks a single array-method argument against the receiver's element type (D-351,
    /// <see cref="ArrayTypeDescriptor"/>) — the shared compatibility rule <c>contains(v:
    /// T)</c> (D-371) established and <c>append(value: T)</c>/<c>insert(index: int,
    /// value: T)</c> (Sprint 9 Increment C0a-2, D-373) reuse verbatim rather than
    /// duplicate. A mismatch is E0004 (never a new code); no descriptor available stays
    /// permissive (no check runs). The match is nominal, not merely the flat
    /// <see cref="GrobType"/> tag: a named-struct element (date/guid, D-303) checks the
    /// argument's struct name via <see cref="IsStructNominalMismatch"/>, and a nested-
    /// array element (int[][]) checks descriptor identity via
    /// <see cref="ArrayElementAssignable"/>, mirroring the typed-function-argument checks.
    /// </summary>
    private void CheckArrayElementArgument(
            MemberAccessExpr memberAccess, GrobType argType, Expression argExpr, ArrayTypeDescriptor? descriptor) {
        if (descriptor is null || argType == GrobType.Error || argType == GrobType.Unknown) {
            return;
        }
        // A function element takes only a function of the shape the array records, where
        // both shapes are tracked (D-463).
        bool compatible = IsAssignableToElementShape(argType, argExpr, descriptor.ElementKind, descriptor.ElementFunctionDescriptor);
        // Nested-array element identity (D-351): the flat GrobType.Array tag does not
        // distinguish int[][] from string[][], so int[][].contains(string[]) must be
        // rejected — mirroring the typed-function array-argument check (CheckArgument).
        if (compatible && descriptor.ElementKind is GrobType.Array or GrobType.NullableArray &&
                !ArrayElementAssignableAtSite(argExpr, descriptor.ElementArrayDescriptor)) {
            compatible = false;
        }
        // Struct nominal identity (D-303): the flat GrobType.Struct tag does not distinguish
        // date from guid from a user struct, so date[].contains(guid) must be rejected —
        // mirroring the typed-function nominal check (IsStructNominalMismatch, PR #133).
        if (compatible && IsStructNominalMismatch(descriptor.ElementKind, descriptor.ElementNamedTypeName, argExpr)) {
            compatible = false;
        }
        if (!compatible) {
            string argDisplay = GetStructTypeName(argExpr) ?? TypeName(argType);
            string elementDisplay = descriptor.ElementNamedTypeName ?? TypeName(descriptor.ElementKind);
            EmitError(ErrorCatalog.E0004,
                $"Argument to '{memberAccess.Member}' has type '{argDisplay}', which is not assignable to element type '{elementDisplay}'.",
                argExpr.Range);
        }
    }

    /// <summary>
    /// Checks that a single argument (e.g. <c>insert</c>/<c>remove</c>'s <c>index</c>
    /// parameter, Sprint 9 Increment C0a-2, D-373) is <c>int</c> — E0004 if not. Unlike
    /// <see cref="CheckArrayElementArgument"/>, this is never descriptor-dependent: an
    /// <c>index: int</c> parameter's type is always statically known regardless of the
    /// receiver's element type. An argument that is itself an error, already reported where
    /// it was written, adds no second diagnostic.
    /// </summary>
    private void CheckArrayIntArgument(MemberAccessExpr memberAccess, GrobType argType, Expression argExpr, string parameterLabel) {
        if (argType is GrobType.Error or GrobType.Unknown or GrobType.Int) return;
        EmitError(ErrorCatalog.E0004,
            $"Argument '{parameterLabel}' to '{memberAccess.Member}' has type '{TypeName(argType)}', which is not assignable to parameter of type 'int'.",
            argExpr.Range);
    }

    /// <summary>
    /// Validates one of the four in-place-mutating array members — <c>append(value: T)</c>,
    /// <c>insert(index: int, value: T)</c>, <c>remove(index: int)</c>, <c>clear()</c>
    /// (Sprint 9 Increment C0a-2, D-373) — completing the <c>T[]</c> surface D-371 began.
    /// All four reuse <see cref="FindReadonlyRoot"/> (<c>TypeChecker.Statements.cs</c>) —
    /// its first call from a method-call site rather than an assignment/compound-
    /// assignment/increment target — to reject mutation reached through a <c>readonly</c>
    /// binding (E0204) before any arity/type validation runs. No <c>const</c> path is
    /// needed: D-289 already bars array literals as <c>const</c> right-hand sides, so no
    /// <c>const</c>-bound array can exist to check. All four resolve
    /// <see cref="GrobType.Unknown"/> (void), matching <c>each</c>'s existing precedent
    /// (D-362) rather than setting <see cref="CallExpr.ResolvedReturnType"/>.
    /// </summary>
    private GrobType ValidateArrayMutatingMethodCall(
            CallExpr node, MemberAccessExpr memberAccess, GrobType[] argTypes) {
        // E0204 (readonly receiver) and the arity/argument-type diagnostics are
        // independent root causes, so emit E0204 then fall through to the arity and
        // per-argument checks rather than returning early — collecting both, as the
        // "no cap on compile-time errors" invariant requires and as the
        // assignment-target readonly path (VisitAssignment) already does.
        if (FindReadonlyRoot(memberAccess.Target) is not null) {
            EmitError(ErrorCatalog.E0204,
                $"Cannot call mutating method '{memberAccess.Member}' on `readonly` binding.",
                memberAccess.Range);
        }
        ArrayTypeDescriptor? descriptor = ArrayDescriptorOf(memberAccess.Target);
        switch (memberAccess.Member) {
            case "append":
                if (MemberArgCountMatches(node, memberAccess, argTypes.Length, 1)) {
                    CheckArrayElementArgument(memberAccess, argTypes[0], node.Arguments[0].Value, descriptor);
                    RecordWideningAt(node, 0, argTypes[0], descriptor?.ElementKind);
                }
                break;
            case "insert":
                if (MemberArgCountMatches(node, memberAccess, argTypes.Length, 2)) {
                    CheckArrayIntArgument(memberAccess, argTypes[0], node.Arguments[0].Value, "index");
                    CheckArrayElementArgument(memberAccess, argTypes[1], node.Arguments[1].Value, descriptor);
                    RecordWideningAt(node, 1, argTypes[1], descriptor?.ElementKind);
                }
                break;
            case "remove":
                if (MemberArgCountMatches(node, memberAccess, argTypes.Length, 1)) {
                    CheckArrayIntArgument(memberAccess, argTypes[0], node.Arguments[0].Value, "index");
                }
                break;
            case "clear":
                MemberArgCountMatches(node, memberAccess, argTypes.Length, 0);
                break;
        }
        node.IsVoidReturn = true;
        return GrobType.Unknown;
    }

    // Sprint 9 Increment C0b-2a (D-377): the map method-family members — get(key) and
    // contains(key). Sprint 9 Increment C0b-2b (D-378): the three in-place-mutating
    // members — set(key, value)/remove(key)/clear() — complete the surface.
    // length/isEmpty/keys/values are properties, resolved separately via
    // ResolveMapPropertyAccess.

    /// <summary>
    /// Validates a <c>get(key)</c>/<c>contains(key)</c> call (Sprint 9 Increment C0b-2a,
    /// D-377) and returns its result type. <c>get</c>'s result type is derived by
    /// <see cref="MapValueResultType"/> — the same derivation <see cref="VisitIndex"/>
    /// uses for <c>m[k]</c> — so the two are provably in agreement. <c>contains</c> is
    /// key-membership (unlike the array's <c>contains(v: T)</c>, which is
    /// value-membership, D-371) — a deliberate asymmetry, not an oversight. Both take a
    /// single <c>K</c> (<c>string</c>, fixed in v1) argument, checked by
    /// <see cref="CheckMapKeyArgument"/>; a mismatch is <see cref="ErrorCatalog.E0004"/>,
    /// never a new code. <c>get</c>'s result carries the value's struct name, array
    /// descriptor or function shape (D-463), as <c>m[k]</c> does.
    /// </summary>
    private GrobType ValidateMapMethodCall(CallExpr node, MemberAccessExpr memberAccess, GrobType[] argTypes) {
        MapTypeDescriptor? descriptor = MapDescriptorOf(memberAccess.Target);
        switch (memberAccess.Member) {
            case "get": {
                    GrobType resultType = MapValueResultType(descriptor);
                    node.ResolvedReturnType = resultType;
                    if (!MemberArgCountMatches(node, memberAccess, argTypes.Length, 1)) {
                        return resultType;
                    }
                    CheckMapKeyArgument(memberAccess, argTypes[0], node.Arguments[0].Value);
                    if (descriptor?.ValueNamedTypeName is string namedTypeName) {
                        _callResultStructNames[node] = namedTypeName;
                    }
                    if (descriptor?.ValueArrayDescriptor is ArrayTypeDescriptor valueArrayDescriptor) {
                        _callResultArrayDescriptors[node] = valueArrayDescriptor;
                    }
                    if (descriptor?.ValueFunctionDescriptor is FunctionTypeDescriptor valueFunctionDescriptor) {
                        _callResultDescriptors[node] = valueFunctionDescriptor;
                    }
                    return resultType;
                }
            case "contains":
                node.ResolvedReturnType = GrobType.Bool;
                if (!MemberArgCountMatches(node, memberAccess, argTypes.Length, 1)) {
                    return GrobType.Bool;
                }
                CheckMapKeyArgument(memberAccess, argTypes[0], node.Arguments[0].Value);
                return GrobType.Bool;
            case "set":
            case "remove":
            case "clear":
                return ValidateMapMutatingMethodCall(node, memberAccess, argTypes);
            default:
                return EmitErrorAndReturn(ErrorCatalog.E1002,
                    $"Type 'map<string, V>' has no member '{memberAccess.Member}'.", memberAccess.Range);
        }
    }

    /// <summary>
    /// Validates one of the three in-place-mutating map members — <c>set(key: K, value:
    /// V)</c>, <c>remove(key: K)</c>, <c>clear()</c> (Sprint 9 Increment C0b-2b, D-378) —
    /// completing the <c>map&lt;K, V&gt;</c> surface D-374/D-376/D-377 began. Mirrors
    /// <see cref="ValidateArrayMutatingMethodCall"/> exactly: <see cref="FindReadonlyRoot"/>
    /// (<c>TypeChecker.Statements.cs</c>) rejects mutation reached through a
    /// <c>readonly</c> binding (E0204) before any arity/type validation runs, without
    /// early-returning, so an independent arity/argument-type diagnostic (E0003/E0004)
    /// can still be collected alongside it. All three resolve
    /// <see cref="GrobType.Unknown"/> (void), matching the array precedent.
    /// </summary>
    private GrobType ValidateMapMutatingMethodCall(
            CallExpr node, MemberAccessExpr memberAccess, GrobType[] argTypes) {
        if (FindReadonlyRoot(memberAccess.Target) is not null) {
            EmitError(ErrorCatalog.E0204,
                $"Cannot call mutating method '{memberAccess.Member}' on `readonly` binding.",
                memberAccess.Range);
        }
        MapTypeDescriptor? descriptor = MapDescriptorOf(memberAccess.Target);
        switch (memberAccess.Member) {
            case "set":
                if (MemberArgCountMatches(node, memberAccess, argTypes.Length, 2)) {
                    CheckMapKeyArgument(memberAccess, argTypes[0], node.Arguments[0].Value);
                    CheckMapValueArgument(memberAccess, argTypes[1], node.Arguments[1].Value, descriptor);
                    RecordWideningAt(node, 1, argTypes[1], descriptor?.ValueKind);
                }
                break;
            case "remove":
                if (MemberArgCountMatches(node, memberAccess, argTypes.Length, 1)) {
                    CheckMapKeyArgument(memberAccess, argTypes[0], node.Arguments[0].Value);
                }
                break;
            case "clear":
                MemberArgCountMatches(node, memberAccess, argTypes.Length, 0);
                break;
        }
        node.IsVoidReturn = true;
        return GrobType.Unknown;
    }

    /// <summary>
    /// Checks a single map-method key argument's type — <c>K</c> is fixed <c>string</c>
    /// in v1 (Sprint 9 Increment C0b-2a, D-377). A mismatch is <see cref="ErrorCatalog.E0004"/>,
    /// never a new code; permissive on <see cref="GrobType.Unknown"/>/<see cref="GrobType.Error"/>,
    /// mirroring <see cref="CheckArrayElementArgument"/>'s identical latitude. This is a
    /// call-site argument check, unrelated to <see cref="ResolveMapValueDescriptor"/>'s
    /// separate, deliberate non-validation of a type annotation's <c>K</c> argument.
    /// </summary>
    private void CheckMapKeyArgument(MemberAccessExpr memberAccess, GrobType argType, Expression argExpr) {
        if (argType is GrobType.Error or GrobType.Unknown or GrobType.String) return;
        EmitError(ErrorCatalog.E0004,
            $"Argument to '{memberAccess.Member}' has type '{TypeName(argType)}', which is not assignable to key type 'string'.",
            argExpr.Range);
    }

    /// <summary>
    /// Checks a <c>set(key, value)</c> call's <c>value</c> argument against the
    /// receiver's <see cref="MapTypeDescriptor"/> (Sprint 9 Increment C0b-2b, D-378) —
    /// the call-site-argument mirror of <see cref="CheckArrayElementArgument"/>, but
    /// delegating to <see cref="IsMapValueCompatible"/> — the same predicate
    /// <see cref="CheckMapEntryValue"/> (D-376) calls — so the map-literal and
    /// <c>set</c> value checks can never diverge in what they accept; only the
    /// diagnostic wording differs. A mismatch is <see cref="ErrorCatalog.E0004"/>,
    /// never a new code; no descriptor available stays permissive (no check runs).
    /// </summary>
    private void CheckMapValueArgument(
            MemberAccessExpr memberAccess, GrobType argType, Expression argExpr, MapTypeDescriptor? descriptor) {
        if (descriptor is null || IsMapValueCompatible(argType, argExpr, descriptor)) {
            return;
        }
        string argDisplay = GetStructTypeName(argExpr) ?? TypeName(argType);
        string valueDisplay = descriptor.ValueNamedTypeName ?? TypeName(descriptor.ValueKind);
        EmitError(ErrorCatalog.E0004,
            $"Argument to '{memberAccess.Member}' has type '{argDisplay}', which is not assignable to the map's value type '{valueDisplay}'.",
            argExpr.Range);
    }

    /// <summary>
    /// The single map-value assignability predicate, shared by
    /// <see cref="CheckMapEntryValue"/> (map-literal entries, D-376) and
    /// <see cref="CheckMapValueArgument"/> (<c>set(key, value)</c> arguments, D-378) so
    /// the two can never diverge in what they accept. Built from the same primitives
    /// <see cref="CheckArrayElementArgument"/> uses: <see cref="TypesAreAssignable(GrobType, GrobType)"/>,
    /// then nested-array element identity via <see cref="ArrayElementAssignable"/>
    /// (D-351-style — the flat <see cref="GrobType.Array"/> tag does not distinguish
    /// <c>int[]</c> from <c>string[]</c>), then struct nominal identity via
    /// <see cref="IsStructNominalMismatch"/> (D-303-style — the flat
    /// <see cref="GrobType.Struct"/> tag does not distinguish one user type from
    /// another, or from <c>date</c>/<c>guid</c>). Permissive on
    /// <see cref="GrobType.Error"/>/<see cref="GrobType.Unknown"/>, mirroring
    /// <see cref="CheckMapKeyArgument"/>'s identical latitude. Callers own the
    /// null-descriptor guard and their own diagnostic wording.
    /// </summary>
    private bool IsMapValueCompatible(GrobType argType, Expression valueExpr, MapTypeDescriptor descriptor) {
        if (argType is GrobType.Error or GrobType.Unknown) {
            return true;
        }
        // A function value takes only a function of the shape the map records, where both
        // shapes are tracked (D-463).
        bool compatible = IsAssignableToElementShape(argType, valueExpr, descriptor.ValueKind, descriptor.ValueFunctionDescriptor);
        if (compatible && descriptor.ValueKind is GrobType.Array or GrobType.NullableArray &&
                !ArrayElementAssignableAtSite(valueExpr, descriptor.ValueArrayDescriptor)) {
            compatible = false;
        }
        if (compatible && IsStructNominalMismatch(descriptor.ValueKind, descriptor.ValueNamedTypeName, valueExpr)) {
            compatible = false;
        }
        return compatible;
    }

    /// <summary>
    /// Validates a named-type (D-356, D-426) instance-method call and returns its result
    /// type, driven entirely by the catalogue's method table for
    /// <paramref name="namedType"/> rather than a per-type switch. Delegates
    /// arity/per-argument-type checking to <see cref="CheckNamedTypeMethodArgs"/>. A
    /// method whose return is a nominal struct (e.g. <c>date.addDays</c> returning
    /// <c>date</c>) threads the nominal name through <c>_callResultStructNames</c>
    /// (mirrors <see cref="ResolveNamespaceMemberCall"/>'s native-call threading) so a
    /// <c>:=</c>-bound result resolves further member access. An unrecognised member is
    /// <see cref="ErrorCatalog.E1002"/>, matching a user struct's unknown-member handling.
    /// </summary>
    private GrobType ValidateNamedTypeMethodCall(
            CallExpr node, MemberAccessExpr memberAccess, GrobType[] argTypes, NamedTypeSurface namedType) {
        if (!namedType.Methods.TryGetValue(memberAccess.Member, out NamedTypeMethodBinding? method)) {
            return EmitErrorAndReturn(ErrorCatalog.E1002,
                $"Type '{namedType.Definition.Name}' has no member '{memberAccess.Member}'.",
                memberAccess.Range);
        }
        // Overloads are chosen on the positional arguments alone (D-443, D-447): a required
        // parameter cannot be named (D-113), so the position an overload differs at is
        // always positional in a valid call, and a name binds against the one chosen.
        FunctionSignature signature = SelectOverload(method, argTypes[..PositionalArgumentCount(node)]);
        RequireNonGeneric(signature);
        CheckNamedTypeMethodArgs(node, memberAccess, argTypes, signature);
        var returnType = (SignatureType.Concrete)signature.ReturnType;
        if (returnType.NamedTypeName is not null) {
            _callResultStructNames[node] = returnType.NamedTypeName;
        }
        if (NativeArrayDescriptor(returnType) is { } descriptor) _callResultArrayDescriptors[node] = descriptor;
        node.ResolvedReturnType = returnType.Type;
        return returnType.Type;
    }

    /// <summary>
    /// Checks a named-type instance-method call's argument list against
    /// <paramref name="signature"/> on the shared <see cref="ArgumentBinder"/> (D-446): the
    /// binding diagnostics (E0008 to E0011, member wording), then arity
    /// (<see cref="ErrorCatalog.E0003"/>) and per-argument type
    /// (<see cref="ErrorCatalog.E0004"/>) on the bound set. A clean binding is handed to the
    /// compiler on <see cref="CallExpr.ResolvedBinding"/>, each skipped or omitted default
    /// carried as its signature constant, so the method always receives its full arity in
    /// parameter order. A binding problem suppresses the arity and type checks (one
    /// diagnostic per root cause).
    /// </summary>
    private void CheckNamedTypeMethodArgs(
            CallExpr node, MemberAccessExpr memberAccess, GrobType[] argTypes, FunctionSignature signature) {
        if (BindMemberCall(node, memberAccess, argTypes.Length, signature) is not { } binding) return;

        var widen = new bool[binding.SlotArgument.Count];
        for (int p = 0; p < widen.Length; p++) {
            int a = binding.SlotArgument[p];
            if (a == ArgumentBinder.Unbound) continue;
            CheckNamedTypeArgumentType(memberAccess, argTypes[a], node.Arguments[a].Value, signature, p);
            widen[p] = signature.Parameters[p].Type is SignatureType.Concrete concrete && Widens(argTypes[a], concrete.Type);
        }
        node.ResolvedBinding = BoundArguments(binding, widen, signature);
    }

    /// <summary>
    /// Checks one named-type method argument against parameter <paramref name="index"/> of
    /// <paramref name="signature"/>: a function shape takes <see cref="CheckFunctionArgument"/>,
    /// a parameter whose concrete type names a nominal struct (<c>date.isBefore</c>'s
    /// <c>other: date</c>) means "must be exactly that type" (nominal, not the flat
    /// <see cref="GrobType.Struct"/> tag every struct shares), and anything else is
    /// assignability (E0004, at the argument). The wording differs from
    /// <see cref="CheckNativeArgumentType"/>'s (no argument index) and the probe corpus pins
    /// it. An argument that already errored or is <see cref="GrobType.Unknown"/> is not
    /// reported again.
    /// </summary>
    private void CheckNamedTypeArgumentType(
            MemberAccessExpr memberAccess, GrobType argType, Expression argExpr, FunctionSignature signature, int index) {
        if (argType is GrobType.Error or GrobType.Unknown) return;
        if (signature.Parameters[index].Type is SignatureType.FunctionShape shape) {
            CheckFunctionArgument(memberAccess.Member, signature.Parameters[index].Name, argExpr, argType, shape);
            return;
        }
        SignatureType.Concrete expected = ParameterTypeAt(signature, index);
        bool compatible = expected.NamedTypeName is string nominalName
            ? argType == GrobType.Struct && GetStructTypeName(argExpr) == nominalName
            : TypesAreAssignable(argType, expected.Type);
        if (!compatible) {
            EmitError(ErrorCatalog.E0004,
                $"Argument to '{memberAccess.Member}' has type '{TypeName(argType)}', which is not assignable to parameter of type '{expected.NamedTypeName ?? TypeName(expected.Type)}'.",
                argExpr.Range);
        }
    }

    /// <summary>
    /// How many of <paramref name="node"/>'s arguments are positional: those before the first
    /// named one. A positional argument after a named one is a binding error (E0008) and
    /// takes no part in choosing an overload.
    /// </summary>
    private static int PositionalArgumentCount(CallExpr node) =>
        node.Arguments.TakeWhile(a => a.Name is null).Count();

    /// <summary>
    /// The signature of <paramref name="method"/> a call matches (D-443): the first whose
    /// arity admits the arguments and whose function-shaped positions are exactly those
    /// where a function is passed. An <see cref="GrobType.Unknown"/> or
    /// <see cref="GrobType.Error"/> argument matches either. With no match, the primary
    /// signature, so the mismatch is reported against it.
    /// </summary>
    private static FunctionSignature SelectOverload(NamedTypeMethodBinding method, GrobType[] argTypes) =>
        method.Overloads.Count == 0
            ? method.Signature
            : method.Signatures.FirstOrDefault(s => FitsByFunction(s, argTypes, argTypes.Length)) ?? method.Signature;

    /// <summary>
    /// True when <paramref name="signature"/> admits the call's argument count and its
    /// function-shaped positions among the first <paramref name="known"/> are exactly those
    /// where a function is passed.
    /// </summary>
    private static bool FitsByFunction(FunctionSignature signature, GrobType[] argTypes, int known) {
        if (argTypes.Length < signature.RequiredArgumentCount || argTypes.Length > signature.Parameters.Count) return false;
        for (int i = 0; i < known; i++) {
            if (argTypes[i] is GrobType.Unknown or GrobType.Error) continue;
            bool passesFunction = argTypes[i] is GrobType.Function or GrobType.NullableFunction;
            if (passesFunction != signature.Parameters[i].Type is SignatureType.FunctionShape) return false;
        }
        return true;
    }

    /// <summary>
    /// Checks an argument passed where a method expects a function of
    /// <paramref name="shape"/> (D-443): it must be a function, and when its descriptor is
    /// known — a lambda, a named <c>fn</c>, a function-typed binding — it must take the
    /// shape's parameter count, accept the shape's parameter types and return a type the
    /// shape accepts. A shape returning <c>nil</c> accepts any return. Each failure is one
    /// <see cref="ErrorCatalog.E0004"/> at the argument.
    /// </summary>
    private void CheckFunctionArgument(
            string member, string parameterName, Expression argExpr, GrobType argType, SignatureType.FunctionShape shape) {
        string shapeName = SignatureTypeName(shape);
        if (argType != GrobType.Function) {
            EmitError(ErrorCatalog.E0004,
                $"Argument to '{member}' has type '{TypeName(argType)}', which is not assignable to parameter of type '{shapeName}'.",
                argExpr.Range);
            return;
        }
        if (ExpressionDescriptor(argExpr) is not { } descriptor) return;
        if (FunctionArgumentProblem(descriptor, shape) is string problem) {
            EmitError(ErrorCatalog.E0004,
                $"Argument to '{member}' {problem}, but parameter '{parameterName}' expects a function of type '{shapeName}'.",
                argExpr.Range);
        }
    }

    /// <summary>
    /// What makes <paramref name="descriptor"/> unfit for <paramref name="shape"/>, phrased
    /// to follow "Argument to 'm' ", or <see langword="null"/> when it fits. Unknown and
    /// Error types on the descriptor are permissive.
    /// </summary>
    private static string? FunctionArgumentProblem(FunctionTypeDescriptor descriptor, SignatureType.FunctionShape shape) {
        int count = descriptor.ParameterTypes.Count;
        if (count != shape.Parameters.Count) {
            return count == 1 ? "takes 1 parameter" : $"takes {count} parameters";
        }
        for (int i = 0; i < count; i++) {
            GrobType declared = descriptor.ParameterTypes[i];
            if (declared is GrobType.Unknown or GrobType.Error) continue;
            if (!TypesAreAssignable(shape.Parameters[i].Type, declared)) {
                return $"takes '{TypeName(declared)}' as parameter {i + 1}";
            }
        }
        GrobType returned = descriptor.ReturnType;
        if (shape.ReturnType.Type != GrobType.Nil && returned is not (GrobType.Unknown or GrobType.Error) &&
                !TypesAreAssignable(returned, shape.ReturnType.Type)) {
            return $"returns '{TypeName(returned)}'";
        }
        return null;
    }

    /// <summary>A function shape as Grob spells a function type: <c>fn(Match): string</c>.</summary>
    private static string SignatureTypeName(SignatureType.FunctionShape shape) =>
        $"fn({string.Join(", ", shape.Parameters.Select(SignatureTypeName))}): {SignatureTypeName(shape.ReturnType)}";

    /// <summary>A concrete signature type by its nominal name, its element type or its tag.</summary>
    private static string SignatureTypeName(SignatureType.Concrete type) {
        string nullable = type.IsNullable ? "?" : "";
        if (type.NamedTypeName is string name) return name + nullable;
        if (type.ElementType is { } element) return SignatureTypeName(element) + "[]" + nullable;
        return TypeName(type.Type);
    }

    /// <summary>
    /// Validates a primitive-receiver (D-066, <c>string</c> first) instance-method call
    /// and returns its result type, driven entirely by the signatures in
    /// <paramref name="surface"/> (D-426) — the primitive analogue of
    /// <see cref="ValidateNamedTypeMethodCall"/>, minus the nominal-return threading no
    /// primitive method needs. Sets <see cref="CallExpr.ResolvedPrimitiveNativeName"/> so
    /// the compiler rewrites the call to the qualified native, receiver injected as
    /// arg[0]. An array return that declares its element type (<c>split</c>'s
    /// <c>string[]</c>, gate report F4) threads it through
    /// <c>_callResultArrayDescriptors</c> (D-351) the same way a declared-return-type array
    /// does, so a chained index/for-in over the result resolves a real element type rather
    /// than falling back to the generic untracked-array <see cref="GrobType.Unknown"/>
    /// permissiveness.
    /// </summary>
    private GrobType ValidatePrimitiveMemberCall(
            CallExpr node, MemberAccessExpr memberAccess, GrobType[] argTypes, PrimitiveMemberSurface surface) {
        if (!surface.Methods.TryGetValue(memberAccess.Member, out PrimitiveMethodEntry? method)) {
            return EmitErrorAndReturn(ErrorCatalog.E1002,
                $"Type '{TypeName(surface.Receiver)}' has no member '{memberAccess.Member}'.",
                memberAccess.Range);
        }
        FunctionSignature signature = method.Signature;
        RequireNonGeneric(signature);
        CheckPrimitiveMemberArgs(node, memberAccess, argTypes, signature);
        var returnType = (SignatureType.Concrete)signature.ReturnType;
        node.ResolvedReturnType = returnType.Type;
        node.ResolvedPrimitiveNativeName = method.QualifiedNativeName;
        if (NativeArrayDescriptor(returnType) is { } descriptor) _callResultArrayDescriptors[node] = descriptor;
        return returnType.Type;
    }

    /// <summary>
    /// The element descriptor (D-351) a native's <c>T[]</c> return or property type
    /// declares: the element's kind, its named type and any nested element, so a for-in or
    /// index over the result resolves the element's members (D-440). <see langword="null"/>
    /// when <paramref name="type"/> is not an array or declares no element type.
    /// </summary>
    private static ArrayTypeDescriptor? NativeArrayDescriptor(SignatureType.Concrete type) =>
        type.ElementType is { } element
            ? new ArrayTypeDescriptor(element.Type, element.NamedTypeName, NativeArrayDescriptor(element))
            : null;

    /// <summary>
    /// Binds a primitive or named-type method call against <paramref name="signature"/> on
    /// the shared <see cref="ArgumentBinder"/> and reports its one root cause, if any: a
    /// binding problem (E0008 to E0011), a required parameter left unbound (E0003, naming
    /// it) or too many positionals (E0003, counted). Returns the binding when it is clean,
    /// otherwise <see langword="null"/>.
    /// </summary>
    private ArgumentBinding? BindMemberCall(
            CallExpr node, MemberAccessExpr memberAccess, int suppliedCount, FunctionSignature signature) {
        var parameters = new SignatureParameters(signature);
        ArgumentBinding binding = ArgumentBinder.Bind(node.Arguments, parameters);
        BindingWording callee = BindingWording.ForNative(memberAccess.Member);
        if (ReportBindingProblems(node, binding, callee)) return null;
        if (binding.MissingRequired) {
            EmitMissingRequiredError(node, callee, parameters, binding);
            return null;
        }
        if (binding.TooManyPositionals) {
            EmitMemberArityError(node, memberAccess, suppliedCount, signature.RequiredArgumentCount, signature.Parameters.Count);
            return null;
        }
        return binding;
    }

    /// <summary>
    /// Checks a primitive-member method call's argument list against
    /// <paramref name="signature"/> — a required-to-full arity range (<see
    /// cref="ErrorCatalog.E0003"/>, D-365 generalising the previous exact-match check the
    /// same way <see cref="CheckNativeCall"/> already does for namespace natives) then
    /// per-argument type (<see cref="ErrorCatalog.E0004"/>) over only the arguments
    /// actually supplied. The primitive analogue of <see cref="CheckNamedTypeMethodArgs"/>,
    /// minus nominal parameters — no primitive parameter in the current surface needs
    /// "must be this exact nominal type" (every parameter is a flat <see cref="GrobType"/>).
    /// </summary>
    private void CheckPrimitiveMemberArgs(
            CallExpr node, MemberAccessExpr memberAccess, GrobType[] argTypes, FunctionSignature signature) {
        if (BindMemberCall(node, memberAccess, argTypes.Length, signature) is not { } binding) return;

        var widen = new bool[binding.SlotArgument.Count];
        for (int p = 0; p < widen.Length; p++) {
            int a = binding.SlotArgument[p];
            if (a == ArgumentBinder.Unbound) continue;
            GrobType expected = ParameterTypeAt(signature, p).Type;
            CheckPrimitiveArgumentType(memberAccess, argTypes[a], node.Arguments[a].Value, expected);
            widen[p] = Widens(argTypes[a], expected);
        }
        node.ResolvedBinding = BoundArguments(binding, widen, signature);
    }

    /// <summary>
    /// Checks one primitive-member argument against its parameter's type (E0004, at the
    /// argument). An argument that already errored or is <see cref="GrobType.Unknown"/> is
    /// not reported again.
    /// </summary>
    private void CheckPrimitiveArgumentType(MemberAccessExpr memberAccess, GrobType argType, Expression argExpr, GrobType expected) {
        if (argType is GrobType.Error or GrobType.Unknown || TypesAreAssignable(argType, expected)) return;
        EmitError(ErrorCatalog.E0004,
            $"Argument to '{memberAccess.Member}' has type '{TypeName(argType)}', which is not assignable to parameter of type '{TypeName(expected)}'.",
            argExpr.Range);
    }

    /// <summary>
    /// Guard for an array or map member call, which records no signature to bind against
    /// (R-56): a named argument is refused (<see cref="RefuseNamedArguments(CallExpr, string)"/>,
    /// E0011), otherwise the supplied count must be <paramref name="expectedCount"/>
    /// (<see cref="ErrorCatalog.E0003"/>). Returns <c>true</c> when it is and per-argument
    /// checking should proceed.
    /// </summary>
    private bool MemberArgCountMatches(
            CallExpr node, MemberAccessExpr memberAccess, int suppliedCount, int expectedCount) {
        // A name has nothing to bind to (R-56): refuse it, and skip the arity check that
        // would count it as the root cause too.
        if (RefuseNamedArgumentsTo(node, memberAccess.Member)) return false;
        if (suppliedCount == expectedCount) return true;
        EmitMemberArityError(node, memberAccess, suppliedCount, expectedCount, expectedCount);
        return false;
    }

    /// <summary>
    /// Reports E0003 for a member call whose argument list does not satisfy a signature
    /// of <paramref name="requiredCount"/> to <paramref name="fullArity"/> parameters,
    /// worded as native arity messages are: the bare member name, a single number or a
    /// "between" range, and the count the call supplied.
    /// </summary>
    private void EmitMemberArityError(
            CallExpr node, MemberAccessExpr memberAccess, int suppliedCount, int requiredCount, int fullArity) {
        string suppliedVerb = suppliedCount == 1 ? "was" : "were";
        string expectedPhrase = requiredCount == fullArity
            ? $"{fullArity} {Plural(fullArity, ArgumentNoun)}"
            : $"between {requiredCount} and {fullArity} {ArgumentNoun}s";
        EmitError(ErrorCatalog.E0003,
            $"'{memberAccess.Member}' expects {expectedPhrase}, but {suppliedCount} {suppliedVerb} supplied.",
            node.Range);
    }

    /// <summary>
    /// Validates a call against a resolved <paramref name="fn"/> under the D-113
    /// calling convention: positional arguments first, then named arguments, with
    /// only defaulted parameters eligible to be named. The shared
    /// <see cref="ArgumentBinder"/> binds the call; its problems become the four
    /// call-site diagnostics (E0008 to E0011) with the script-function wording. Arity
    /// (E0003) and per-argument type (E0004) are checked on the bound set, and a binding
    /// error suppresses them to keep one diagnostic per root cause. A clean binding is
    /// handed to the compiler on <see cref="CallExpr.ResolvedBinding"/>.
    /// </summary>
    private void CheckCall(CallExpr node, FnDecl fn, GrobType[] argTypes) {
        var parameters = new ScriptParameters(fn);
        ArgumentBinding binding = ArgumentBinder.Bind(node.Arguments, parameters);
        BindingWording callee = BindingWording.ForScriptFunction(fn.Name);
        if (ReportBindingProblems(node, binding, callee)) return;

        // Arity (E0003) on the bound set: a required (defaultless) parameter left
        // unbound is named; too many positionals is counted.
        if (binding.MissingRequired) {
            EmitMissingRequiredError(node, callee, parameters, binding);
            return;
        }
        if (binding.TooManyPositionals) {
            EmitArityError(node, fn);
            return;
        }

        // Type (E0004) on each caller-supplied argument, in parameter order. Default-filled
        // slots were checked at the declaration site, and are not widened (R-58 keeps
        // parameter defaults on its own branch).
        var widen = new bool[binding.SlotArgument.Count];
        for (int p = 0; p < binding.SlotArgument.Count; p++) {
            int a = binding.SlotArgument[p];
            if (a == ArgumentBinder.Unbound) continue;
            Expression value = node.Arguments[a].Value;
            GrobType parameterType = CheckBoundArgumentType(fn, p, argTypes[a], value.Range, value);
            widen[p] = Widens(argTypes[a], parameterType);
        }

        node.ResolvedBinding = BoundArguments(binding, widen, signature: null);
    }

    /// <summary>
    /// Emits the arity diagnostic (E0003) for a call whose bound argument set does
    /// not satisfy <paramref name="fn"/>. The expected count renders as a single
    /// number when every parameter is required, or a range when some have defaults.
    /// </summary>
    private void EmitArityError(CallExpr node, FnDecl fn) {
        int paramCount = fn.Parameters.Count;
        int required = fn.Parameters.Count(pm => pm.DefaultValue is null);
        int supplied = node.Arguments.Count;
        string expectation = required == paramCount
            ? $"{paramCount} {Plural(paramCount, ArgumentNoun)}"
            : $"between {required} and {paramCount} arguments";
        string suppliedVerb = supplied == 1 ? "was" : "were";
        EmitError(ErrorCatalog.E0003,
            $"Function '{fn.Name}' expects {expectation}, but {supplied} {suppliedVerb} supplied.",
            node.Range);
    }

    /// <summary>Returns <paramref name="noun"/> pluralised for a count of <paramref name="n"/>.</summary>
    private static string Plural(int n, string noun) => n == 1 ? noun : noun + "s";

    // SonarCloud S1192: "argument" is the noun in every arity-mismatch message across
    // this file (positional-call, native-call and date-method arity checks) — a shared
    // constant rather than four independent literals.
    private const string ArgumentNoun = "argument";

    /// <summary>
    /// Checks one bound argument's type against its parameter (E0004). An Unknown
    /// parameter type (a deferred type) is permissive, and cascade suppression
    /// covers an argument that already errored. Returns the parameter's resolved type,
    /// which the caller reads to decide whether the argument widens (R-58).
    /// </summary>
    private GrobType CheckBoundArgumentType(
            FnDecl fn, int paramIndex, GrobType argType, SourceRange valueRange, Expression? argExpr) {
        // Resolve the parameter with its structural descriptor so a function-typed
        // parameter is checked against the argument's descriptor, not merely fn-to-fn
        // (D-326; Fix J).
        // ResolveSignatureType (not ResolveTypeRefFull) so a user-defined struct parameter
        // annotation resolves to a concrete struct kind instead of Unknown; otherwise a
        // non-struct argument to a struct parameter (takesConfig(1)) silently bypasses E0004
        // because the permissive Unknown short-circuits the assignability check (Sprint 6 close).
        (GrobType paramType, string? paramNamedTypeName, FunctionTypeDescriptor? paramDesc, ArrayTypeDescriptor? paramArrayDesc, MapTypeDescriptor? paramMapDesc) = fn.Parameters[paramIndex].Type is not null
            ? ResolveSignatureType(fn.Parameters[paramIndex].Type!)
            : (GrobType.Unknown, null, null, null, null);
        bool isFunctionParam = paramType == GrobType.Function || paramType == GrobType.NullableFunction;
        bool compatible;
        if (isFunctionParam) {
            FunctionTypeDescriptor? argDesc = argExpr is not null ? DescriptorAtSite(argExpr, paramDesc) : null;
            compatible = TypesAreAssignable(argType, paramType, argDesc, paramDesc);
        } else {
            compatible = TypesAreAssignable(argType, paramType);
        }
        // Array element type (D-351) and map value type (D-464): the flat GrobType.Array
        // tag alone does not distinguish int[] from string[], nor the flat GrobType.Map
        // map<string, int> from map<string, string>, so an argument whose element or value
        // type disagrees with the parameter's declared one must still be rejected.
        if (compatible && argExpr is not null &&
                !CollectionIdentityAssignable(paramType, paramArrayDesc, paramMapDesc, argExpr)) {
            compatible = false;
        }
        // Struct nominal identity (originally CodeRabbit review, PR #133, scoped to guid;
        // generalised to all named structs — fix/compiler-struct-nominal-identity): the
        // flat GrobType.Struct tag alone does not distinguish one named struct from
        // another, so an argument constructed as a different struct than the parameter
        // declares (Config vs Other, or guid vs a user struct) must still be rejected.
        if (compatible && argExpr is not null && IsStructNominalMismatch(paramType, paramNamedTypeName, argExpr)) {
            compatible = false;
        }
        if (paramType != GrobType.Unknown && argType != GrobType.Error && !compatible) {
            EmitError(ErrorCatalog.E0004,
                $"Argument to '{fn.Name}' has type '{TypeName(argType)}', which is not assignable to parameter '{fn.Parameters[paramIndex].Name}' of type '{TypeName(paramType)}'.",
                valueRange);
        }
        return paramType;
    }

    /// <summary>
    /// Reports whether a struct-typed target (a parameter, field or return position with
    /// <paramref name="paramType"/> <see cref="GrobType.Struct"/> or
    /// <see cref="GrobType.NullableStruct"/> and declared name <paramref name="paramNamedTypeName"/>)
    /// and <paramref name="argExpr"/>'s own struct name disagree — nominal identity, not
    /// merely the flat <see cref="GrobType.Struct"/> tag, which every named struct shares.
    /// Either side missing a resolvable name (a struct-typed value the checker cannot name,
    /// or a non-struct target) is left alone — this only rejects a definite mismatch between
    /// two known names, one of which may be <c>"guid"</c>.
    /// <para>
    /// The <c>GrobError</c> hierarchy (D-284) is an exception to plain name equality: a
    /// subtype (a leaf, or the root itself) is assignable to any of its ancestors, mirroring
    /// <c>catch</c>'s subtype-matching semantics (the <c>throw</c> check in
    /// <c>TypeChecker.Statements.cs</c> and the <c>catch</c> check in
    /// <c>TypeChecker.ControlFlow.cs</c>, both of which already consult
    /// <see cref="ExceptionHierarchy.IsSubtypeOf"/> directly). Nominal identity applies
    /// only across the hierarchy (an unrelated struct is still rejected), never within it.
    /// </para>
    /// </summary>
    private bool IsStructNominalMismatch(GrobType paramType, string? paramNamedTypeName, Expression argExpr) {
        if (paramType is not (GrobType.Struct or GrobType.NullableStruct)) return false;
        if (paramNamedTypeName is null) return false;

        string? argNamedTypeName = GetStructTypeName(argExpr);
        if (argNamedTypeName is null) return false;

        // A supplied value's type that is a hierarchy subtype of the declared type is
        // assignable regardless of the differing name (leaf-to-root, or leaf-to-leaf via a
        // shared ancestor — the root has no leaf descendants other than itself under
        // IsSubtypeOf's reflexive walk, so this only ever admits leaf-to-root or root-to-root).
        return !StructNameAssignable(argNamedTypeName, paramNamedTypeName);
    }

    /// <inheritdoc/>
    public override GrobType VisitMemberAccess(MemberAccessExpr node) {
        // Precedence (D-342): a namespace receiver (math.pi) is resolved by peeking at the
        // receiver — never visiting it, which would emit E1004 on the namespace itself —
        // BEFORE the struct/anon-struct field-access fall-through below. Every non-namespace
        // receiver falls through to the existing arms unchanged.
        if (TryAnnotateNamespaceReceiver(node.Target, out string namespaceName)) {
            return ResolveNamespaceMemberAccess(node, namespaceName);
        }

        // Sprint 8 Increment D: the two-level namespace chain guid.namespaces.dns.
        // TryAnnotateNamespaceReceiver only recognises a bare identifier receiver, so a
        // chain this deep (node.Target is itself guid.namespaces, a MemberAccessExpr, not
        // an IdentifierExpr) falls through the check above. Rather than generalise
        // namespace-receiver resolution to arbitrary dotted depth, this flattens the
        // specific two-level shape into one lookup key ("namespaces.dns") registered as a
        // flat member of the "guid" namespace (D-149) — see GuidPlugin's constants.
        if (TryFlattenNestedNamespaceMember(node, out string flatNamespaceName, out string flatMemberName)) {
            return ResolveNamespaceMemberAccess(node, flatNamespaceName, flatMemberName);
        }

        GrobType targetType = Visit(node.Target);

        // Cascade suppression: if the target already errored, don't pile on.
        if (targetType == GrobType.Error) return GrobType.Error;

        // Sprint 8 Increment E: a bare '<expr>.formatAs' (D-282/D-320's reserved
        // identifier), not consumed by ResolveFormatAsCall's chain detection — which
        // handles '<expr>.formatAs.table()' etc. without ever visiting this node — means
        // the source wrote '.formatAs' with no valid method chained after it. 'formatAs'
        // can never be a real field/namespace member (E1103 blocks any user binding named
        // it), so this check is unconditional on node.Target's type.
        if (node.Member == "formatAs") {
            node.ResolvedFieldType = GrobType.Error;
            return EmitErrorAndReturn(ErrorCatalog.E1004,
                "formatAs is a compiler-namespace, not a property. Use .formatAs.table(), .formatAs.list(), or .formatAs.csv().",
                node.Range);
        }

        // Using '.' (non-optional) on a nullable receiver is a compile-time error (E0101).
        if (!node.IsOptional && GrobTypeHelpers.IsNullable(targetType)) {
            return EmitErrorAndReturn(ErrorCatalog.E0101,
                $"Member access via '.' on nullable type '{TypeName(targetType)}' may dereference nil. Use '?.' to chain or '??' to unwrap first.",
                node.Range);
        }

        // D-403: a nullable receiver dispatches once, generically — mirroring
        // ResolveMemberAccessCall's identical D-402 guard rather than a parallel check.
        // DispatchMemberAccessProperty's own arms below match only the exact
        // non-nullable GrobType tag, so without this guard a '?.' receiver fell through
        // all of them to the permissive Unknown fallback regardless of the field's real
        // type (the stale "F3 guard" this closes — no D-### ever recorded it).
        if (GrobTypeHelpers.IsNullable(targetType)) {
            return ResolveNullableMemberAccess(node, targetType);
        }

        return DispatchMemberAccessProperty(node, targetType);
    }

    /// <summary>
    /// Resolves a property access whose receiver is nullable (D-403), mirroring
    /// <see cref="ResolveNullableMemberAccessCall"/>'s D-402 shape exactly. Non-optional
    /// '.' is rejected before this method is ever reached (<see cref="VisitMemberAccess"/>'s
    /// own E0101 guard runs first). '?.' resolves the field against the receiver's
    /// underlying non-nullable type — reusing <see cref="DispatchMemberAccessProperty"/>'s
    /// array/map/primitive/struct arms unchanged rather than a parallel mechanism — and
    /// widens a successful result to its nullable form via
    /// <see cref="GrobTypeHelpers.ToNullable"/>; an <see cref="GrobType.Unknown"/> or
    /// <see cref="GrobType.Error"/> result passes through unchanged, preserving the
    /// existing permissive fallback for anything genuinely unresolvable.
    /// </summary>
    private GrobType ResolveNullableMemberAccess(MemberAccessExpr node, GrobType targetType) {
        GrobType underlyingType = GrobTypeHelpers.ElementType(targetType);
        GrobType underlyingResult = DispatchMemberAccessProperty(node, underlyingType);

        // D-470 (R-66): ResolvedPrimitiveNativeName, which ResolvePrimitiveMemberPropertyAccess
        // set above from the underlying non-nullable primitive type, stays on the node.
        // VisitMemberAccess (Compiler.Expressions.cs) checks it before the generic
        // GetProperty path and wraps the rewrite in an IsNil guard when the access is '?.',
        // so a nil receiver never reaches the native. Earlier (D-403) the name was cleared
        // here, which sent a non-nil nullable primitive to GetProperty and faulted the VM.

        if (underlyingResult is GrobType.Unknown or GrobType.Error) return underlyingResult;

        GrobType widened = GrobTypeHelpers.ToNullable(underlyingResult);
        node.ResolvedFieldType = widened;
        return widened;
    }

    /// <summary>
    /// Dispatches a bare property access to its receiver-kind-specific resolver —
    /// registered named type (D-356), primitive (D-066), struct/anon-struct field
    /// (Sprint 6), array/map (Sprint 9 C0a-1/C0b-2a) — or the permissive
    /// <see cref="GrobType.Unknown"/> fallback for anything else. Extracted from
    /// <see cref="VisitMemberAccess"/> so <see cref="ResolveNullableMemberAccess"/> can
    /// reuse the identical dispatch against a receiver's underlying non-nullable type
    /// (D-403) without duplicating it, mirroring <see cref="DispatchMemberAccessCall"/>'s
    /// identical extraction for the call path (D-402). <paramref name="targetType"/> is
    /// always non-nullable by the time this runs — the caller guarantees it.
    /// </summary>
    private GrobType DispatchMemberAccessProperty(MemberAccessExpr node, GrobType targetType) {
        // D-356: instance properties on a registered named type (guid, date, ...) —
        // none has UserTypeInfo/declared fields (never constructed via '{ }' braces) for
        // ResolveStructFieldAccess to consult, so their property surfaces are resolved
        // directly by struct name ahead of the field-access fall-through below.
        if (TryResolveKnownStructPropertyAccess(node, targetType) is GrobType knownStructResult) {
            return knownStructResult;
        }

        // D-066: primitive instance-property dispatch (string first).
        if (_catalogue.TryGetPrimitiveMembers(targetType, out PrimitiveMemberSurface? primitiveSurface)) {
            return ResolvePrimitiveMemberPropertyAccess(node, primitiveSurface);
        }

        // Resolve struct field access: look up the field in the user type registry and
        // annotate the node so the compiler can emit typed opcodes and chain nested access.
        if (targetType == GrobType.Struct || targetType == GrobType.NullableStruct) {
            return ResolveStructFieldAccess(node);
        }

        // Anonymous struct: structural field access via the synthesised type registry.
        if (targetType == GrobType.AnonStruct || targetType == GrobType.NullableAnonStruct) {
            return ResolveStructFieldAccess(node);
        }

        // Sprint 9 Increment C0a-1 (D-371) / C0b-2a (D-377): array and map properties.
        if (ResolveCollectionPropertyAccess(node, targetType) is GrobType collectionResult) {
            return collectionResult;
        }

        // R-67 (D-471): 'fn(...): R' (GrobType.Function) is a receiver of known type that
        // grob-type-registry.md records as permanently memberless, so every member on it is
        // E1002 rather than the permissive fall-through below. D-377 left it as that
        // fall-through's sole receiver and called the arm terminal; the fall-through now
        // serves the receivers R-67 leaves permissive, such as one of unknown type.
        if (targetType == GrobType.Function) {
            return ReportFunctionValueHasNoMember(node);
        }

        // For an Unknown-typed target the result type is Unknown so downstream '??'
        // operators remain permissive and do not emit false positives.
        return GrobType.Unknown;
    }

    /// <summary>
    /// Resolves a bare property access on an array or map receiver, or
    /// <see langword="null"/> when <paramref name="targetType"/> is neither — the shared
    /// dispatch <see cref="VisitMemberAccess"/> consults, extracted (alongside
    /// <see cref="TryResolveKnownStructPropertyAccess"/>'s identical shape) to keep its
    /// own cognitive complexity under the analyser bar. Arrays stay structural
    /// (D-351/D-356/D-363, C0a-1/D-371) rather than joining either registry; maps
    /// (C0b-2a/D-377) mirror that shape.
    /// </summary>
    private GrobType? ResolveCollectionPropertyAccess(MemberAccessExpr node, GrobType targetType) {
        if (targetType == GrobType.Array) return ResolveArrayPropertyAccess(node);
        if (targetType == GrobType.Map) return ResolveMapPropertyAccess(node);
        return null;
    }

    /// <summary>
    /// Resolves a bare (non-call) property access on a map receiver — <c>length</c>,
    /// <c>isEmpty</c>, <c>keys</c> and <c>values</c>, the Sprint 9 Increment C0b-2a
    /// (D-377) query-property surface. <c>keys</c>/<c>values</c> additionally populate
    /// <see cref="_memberAccessArrayDescriptors"/> so a chained access on the result
    /// (<c>m.keys.first()</c>, <c>m.values.contains(x)</c>) resolves its element type
    /// instead of degrading to <see cref="GrobType.Unknown"/>. Method-family members
    /// (<c>get</c>, <c>contains</c>) are resolved only via a call
    /// (<see cref="ValidateMapMethodCall"/>); a bare reference to one here is an
    /// unrecognised member, mirroring <see cref="ResolveArrayPropertyAccess"/>'s
    /// identical rule.
    /// </summary>
    private GrobType ResolveMapPropertyAccess(MemberAccessExpr node) {
        // R-104, D-469: the four members below are read-only properties; recorded so an
        // assignment to one is E0204. A method-family name falls through to E1002.
        if (node.Member is "length" or "isEmpty" or "keys" or "values") {
            _builtInPropertyReceivers[node] = MapReceiverName;
        }
        if (node.Member == "length") {
            node.ResolvedFieldType = GrobType.Int;
            return GrobType.Int;
        }
        if (node.Member == "isEmpty") {
            node.ResolvedFieldType = GrobType.Bool;
            return GrobType.Bool;
        }
        if (node.Member == "keys") {
            node.ResolvedFieldType = GrobType.Array;
            // K is always 'string' in v1 (ResolveMapValueDescriptor never validates K).
            _memberAccessArrayDescriptors[node] = new ArrayTypeDescriptor(GrobType.String);
            return GrobType.Array;
        }
        if (node.Member == "values") {
            node.ResolvedFieldType = GrobType.Array;
            MapTypeDescriptor? descriptor = MapDescriptorOf(node.Target);
            if (descriptor is not null) {
                _memberAccessArrayDescriptors[node] = new ArrayTypeDescriptor(
                    descriptor.ValueKind, descriptor.ValueNamedTypeName, descriptor.ValueArrayDescriptor,
                    descriptor.ValueFunctionDescriptor);
            }
            return GrobType.Array;
        }
        return EmitErrorAndReturn(ErrorCatalog.E1002,
            $"Type 'map<string, V>' has no member '{node.Member}'.", node.Range);
    }

    /// <summary>
    /// Resolves a bare (non-call) property access on an array receiver — <c>length</c>
    /// and <c>isEmpty</c>, the two properties in the Sprint 9 Increment C0a-1 (D-371)
    /// surface. Method-family members (<c>first</c>, <c>filter</c>, ...) are resolved
    /// only via a call (<see cref="ValidateArrayMethodCall"/>); a bare reference to one
    /// here is an unrecognised member, mirroring
    /// <see cref="ResolveNamedTypePropertyAccess"/>/<see cref="ResolvePrimitiveMemberPropertyAccess"/>'s
    /// identical rule for their own receivers.
    /// </summary>
    private GrobType ResolveArrayPropertyAccess(MemberAccessExpr node) {
        // R-104, D-469: both members are read-only properties; recorded so an assignment
        // to one is E0204.
        if (node.Member is "length" or "isEmpty") {
            _builtInPropertyReceivers[node] = ArrayReceiverName;
        }
        if (node.Member == "length") {
            node.ResolvedFieldType = GrobType.Int;
            return GrobType.Int;
        }
        if (node.Member == "isEmpty") {
            node.ResolvedFieldType = GrobType.Bool;
            return GrobType.Bool;
        }
        return EmitErrorAndReturn(ErrorCatalog.E1002,
            $"Type 'T[]' has no member '{node.Member}'.", node.Range);
    }

    /// <summary>
    /// Resolves a bare property access on a named type's (D-356, D-426) struct receiver
    /// by name, or <see langword="null"/> when <paramref name="targetType"/> is not
    /// <see cref="GrobType.Struct"/> or the receiver names no type the catalogue holds —
    /// the shared dispatch <see cref="VisitMemberAccess"/> consults, extracted to keep its
    /// own cognitive complexity under the analyser bar.
    /// </summary>
    private GrobType? TryResolveKnownStructPropertyAccess(MemberAccessExpr node, GrobType targetType) {
        if (targetType != GrobType.Struct) return null;
        string? structTypeName = GetStructTypeName(node.Target);
        return structTypeName is not null && _catalogue.TryGetNamedType(structTypeName, out NamedTypeSurface? namedType)
            ? ResolveNamedTypePropertyAccess(node, namedType)
            : null;
    }

    // -----------------------------------------------------------------------
    // Namespace member access (D-342) — the shared precedence rule for the three
    // call sites (VisitIdentifier E1004, VisitCall, VisitMemberAccess).
    // -----------------------------------------------------------------------

    /// <summary>
    /// Reports whether <paramref name="target"/> is a registered-namespace receiver, and
    /// if so annotates the receiver identifier for the §3.1.1 invariant WITHOUT visiting
    /// it. Visiting the receiver would route it through <see cref="VisitIdentifier"/> and
    /// emit E1004 (namespace-as-value) on a perfectly valid <c>math.pi</c> — the ordering
    /// hazard D-342 exists to close. The identifier resolves to its <see cref="NamespaceDecl"/>
    /// (a namespace is not a value, so its type stays <see cref="GrobType.Unknown"/>).
    /// </summary>
    /// <remarks>
    /// Resolves through <see cref="LookupSymbol"/> — not a bare
    /// <see cref="NativeCatalogue.IsNamespace"/> name check — so a local variable or
    /// parameter that happens to share a namespace's name (e.g. a <c>Config</c>-typed
    /// parameter called <c>math</c>) correctly shadows the global namespace and falls
    /// through to ordinary member-access resolution instead of always winning (PR #127
    /// review). Only the closest-scoped symbol resolving to an actual
    /// <see cref="NamespaceDecl"/> takes the namespace branch.
    /// </remarks>
    private bool TryAnnotateNamespaceReceiver(Expression target, out string namespaceName) {
        namespaceName = string.Empty;
        if (target is not IdentifierExpr id) return false;

        Symbol? symbol = LookupSymbol(id.Name);
        if (symbol?.DeclarationNode is not NamespaceDecl namespaceDecl) return false;

        namespaceName = id.Name;
        id.ResolvedType = GrobType.Unknown;
        id.Declaration = namespaceDecl;
        return true;
    }

    /// <summary>
    /// Reports whether <paramref name="node"/> is the outer step of a two-level namespace
    /// member chain (<c>guid.namespaces.dns</c>, Sprint 8 Increment D) — <paramref
    /// name="node"/>'s own target is itself a <see cref="MemberAccessExpr"/> whose target
    /// is a namespace identifier, AND the flattened two-segment key
    /// (<c>"namespaces.dns"</c>) is an actually-registered member. That last check is
    /// what distinguishes a genuine nested-namespace chain from an ordinary instance-member
    /// access on a namespace CONSTANT's value (<c>guid.empty.isEmpty</c> — <c>guid.empty</c>
    /// is one namespace-qualified segment, and <c>.isEmpty</c> is a plain instance property
    /// on the resulting guid value, not a second namespace segment); without the catalogue
    /// gate the flattening would misfire on that shape, looking up the nonsensical key
    /// <c>"empty.isEmpty"</c>. Flattens rather than generalising namespace-receiver
    /// resolution to arbitrary dotted depth (D-149; <c>guid.namespaces.dns</c> is registered
    /// as one flat constant key). Annotates the innermost identifier for §3.1.1, exactly as
    /// <see cref="TryAnnotateNamespaceReceiver"/> does for the one-level case.
    /// </summary>
    private bool TryFlattenNestedNamespaceMember(MemberAccessExpr node, out string namespaceName, out string memberName) {
        namespaceName = string.Empty;
        memberName = string.Empty;
        if (node.Target is not MemberAccessExpr inner) return false;
        if (!TryAnnotateNamespaceReceiver(inner.Target, out string innerNamespaceName)) return false;

        string candidateMemberName = $"{inner.Member}.{node.Member}";
        if (!_namespaces.HasMember(innerNamespaceName, candidateMemberName)) return false;

        namespaceName = innerNamespaceName;
        memberName = candidateMemberName;
        // Gate report F1: the compiler emits the whole chain as one GetGlobal from this
        // annotation instead of consulting a registry itself.
        node.ResolvedQualifiedNativeName = $"{innerNamespaceName}.{candidateMemberName}";
        return true;
    }

    /// <summary>
    /// Resolves a bare namespace member access (<c>math.pi</c>). A constant member returns
    /// its declared type; a native member accessed without a call is a callable member typed
    /// as <see cref="GrobType.Function"/> (mirroring a bare user-fn reference); an unknown
    /// member is <see cref="ErrorCatalog.E1003"/>. <paramref name="memberNameOverride"/> is
    /// supplied by <see cref="TryFlattenNestedNamespaceMember"/> for the two-level chain,
    /// where the lookup key is not <paramref name="node"/>'s own <c>Member</c> alone.
    /// </summary>
    private GrobType ResolveNamespaceMemberAccess(
            MemberAccessExpr node, string namespaceName, string? memberNameOverride = null) {
        string memberName = memberNameOverride ?? node.Member;
        if (_namespaces.TryGetConstant(namespaceName, memberName, out SignatureType.Concrete? constantType)) {
            node.ResolvedFieldType = constantType.Type;
            node.ResolvedStructTypeName = constantType.NamedTypeName;
            return constantType.Type;
        }
        // A formatAs member exists only as a call ResolveFormatAsCall rewrites; its
        // runtime-shape signature (gate report F2) does not make it a callable value.
        if (namespaceName != "formatAs" && _namespaces.TryGetNative(namespaceName, memberName, out FunctionSignature? signature)) {
            RequireNonGeneric(signature);
            node.ResolvedFieldType = GrobType.Function;
            return GrobType.Function;
        }
        node.ResolvedFieldType = GrobType.Error;
        return EmitErrorAndReturn(ErrorCatalog.E1003,
            $"Namespace '{namespaceName}' has no member '{memberName}'.",
            node.Range);
    }

    /// <summary>
    /// Resolves a namespace member CALL (<c>math.sqrt(9.0)</c>). A native member is validated
    /// positionally (arity E0003, per-argument type E0004) and resolves to its declared return
    /// type; a constant member or an unknown member is <see cref="ErrorCatalog.E1003"/>. Arguments
    /// are visited regardless so the §3.1.1 invariant holds for any identifier inside them.
    /// </summary>
    private GrobType ResolveNamespaceMemberCall(CallExpr node, MemberAccessExpr memberAccess, string namespaceName) {
        // Sprint 8 Increment E: the function form 'formatAs.table(items, ...)' — bespoke
        // resolution (ResolveFormatAsCall), not the generic ConstantMember/NativeMember
        // dispatch below. Here the receiver is the call's own first argument (unlike the
        // chained form, where it is synthesised from the AST shape); a 0-argument call has
        // no receiver to hand over, so ResolveFormatAsCall reports the arity error itself.
        if (namespaceName == "formatAs") {
            return ResolveFormatAsCall(node, memberAccess.Member, memberAccess.Range,
                node.Arguments.Count > 0 ? node.Arguments[0].Value : null,
                node.Arguments.Count > 0 ? node.Arguments.Skip(1).ToList() : node.Arguments);
        }

        var argTypes = new GrobType[node.Arguments.Count];
        for (int i = 0; i < node.Arguments.Count; i++)
            argTypes[i] = Visit(node.Arguments[i].Value);

        if (_namespaces.TryGetNative(namespaceName, memberAccess.Member, out FunctionSignature? signature)) {
            RequireNonGeneric(signature);
            var returnType = (SignatureType.Concrete)signature.ReturnType;
            memberAccess.ResolvedFieldType = returnType.Type;
            node.ResolvedReturnType = returnType.Type;
            bool bound = CheckNativeCall(node, namespaceName, memberAccess.Member, signature, argTypes);
            // Sprint 8 Increment D: mirrors the user-fn struct-return threading a few
            // lines up in VisitCall — a `:=`-inferred binding from a struct-returning
            // native call (id := guid.newV4()) resolves field/instance-member access the
            // same way a direct struct-construction initialiser already does.
            if (returnType.NamedTypeName is not null) _callResultStructNames[node] = returnType.NamedTypeName;
            if (NativeArrayDescriptor(returnType) is { } descriptor) _callResultArrayDescriptors[node] = descriptor;
            // The literal checks read the first written argument as the first parameter,
            // which holds only for a call that bound cleanly; a refused or mis-counted call
            // has already reported its one root cause.
            if (bound) {
                CheckGuidParseLiteral(node, namespaceName, memberAccess.Member);
                CheckRegexPatternArgument(node, namespaceName, memberAccess.Member);
            }
            return returnType.Type;
        }

        // A constant member cannot be called, and an unknown member does not exist — both
        // are E1003 (no such callable member). No error code distinguishes "not callable"
        // from "unknown" in v1; the message covers both.
        memberAccess.ResolvedFieldType = GrobType.Error;
        return EmitErrorAndReturn(ErrorCatalog.E1003,
            $"Namespace '{namespaceName}' has no member '{memberAccess.Member}'.",
            memberAccess.Range);
    }

    // -----------------------------------------------------------------------
    // formatAs (Sprint 8 Increment E) — the collection-to-string terminators.
    // Not resolved through the catalogue's signatures, which describe only the runtime
    // shape (gate report F2): compile-time column derivation from the Sprint 6 field
    // registry, and the chained-form receiver rewrite, need bespoke resolution the
    // generic positional native-call path does not fit. Both call
    // shapes route into the one resolution core below, ResolveFormatAsCall:
    //   function form  formatAs.table(items)   — via ResolveNamespaceMemberCall
    //   chained form   items.formatAs.table()  — via ResolveMemberAccessCall
    // logically one compile-time rewrite (D-282/D-320), implemented as shared
    // resolution rather than a literal AST substitution (CallExpr/MemberAccessExpr are
    // immutable records with no settable Callee/Target).
    // -----------------------------------------------------------------------

    private enum FormatAsShape { Array, Scalar }

    private static readonly IReadOnlyDictionary<string, FormatAsShape> FormatAsMethods =
        new Dictionary<string, FormatAsShape>(StringComparer.Ordinal) {
            ["table"] = FormatAsShape.Array,
            ["csv"] = FormatAsShape.Array,
            ["list"] = FormatAsShape.Scalar,
        };

    /// <summary>
    /// Detects the chained form's inner receiver: <c>items.formatAs.table(...)</c> parses
    /// as <c>CallExpr(Callee: MemberAccessExpr(Member: methodName, Target:
    /// MemberAccessExpr(Member: "formatAs", Target: items)))</c>. <c>formatAs</c> is a
    /// reserved identifier (D-282/D-320), so no struct field, namespace member or declared
    /// binding can ever be named <c>formatAs</c> — any <see cref="MemberAccessExpr"/> whose
    /// <c>Member</c> is <c>"formatAs"</c> is unambiguously this mechanism, regardless of
    /// what its own <c>Target</c> resolves to (including the degenerate
    /// <c>formatAs.formatAs.table()</c>, which simply fails later when the receiver
    /// — the bare namespace identifier — is visited as an ordinary value and trips the
    /// existing E1004 namespace-as-value arm).
    /// </summary>
    private static bool TryDetectFormatAsChainReceiver(MemberAccessExpr callee, out Expression receiverExpr) {
        if (callee.Target is MemberAccessExpr { Member: "formatAs" } inner) {
            receiverExpr = inner.Target;
            return true;
        }
        receiverExpr = null!;
        return false;
    }

    /// <summary>
    /// Resolves a <c>formatAs</c> call, unifying the function form
    /// (<paramref name="receiverExpr"/> is the call's own first argument, <see
    /// langword="null"/> when none was supplied) and the chained form (<paramref
    /// name="receiverExpr"/> is the chain's inner receiver, always present). Validates the
    /// method name (E1003), the receiver's shape (E0004 — array for <c>table</c>/<c>csv</c>,
    /// a struct value for <c>list</c>), derives the ordered column list from the Sprint 6
    /// field registry, and stores it on <paramref name="node"/> for the compiler.
    /// </summary>
    private GrobType ResolveFormatAsCall(
            CallExpr node, string methodName, SourceRange methodNameRange,
            Expression? receiverExpr, IReadOnlyList<CallArgument> extraArgs) {
        if (!FormatAsMethods.TryGetValue(methodName, out FormatAsShape shape)) {
            if (receiverExpr is not null) Visit(receiverExpr);
            foreach (CallArgument arg in extraArgs) Visit(arg.Value);
            return EmitErrorAndReturn(ErrorCatalog.E1003,
                $"formatAs has no method '{methodName}'. Valid methods are .table(), .list(), and .csv().",
                methodNameRange);
        }

        if (receiverExpr is null) {
            foreach (CallArgument arg in extraArgs) Visit(arg.Value);
            return EmitErrorAndReturn(ErrorCatalog.E0003,
                $"'formatAs.{methodName}' expects at least 1 argument, but 0 were supplied.",
                node.Range);
        }

        GrobType receiverType = Visit(receiverExpr);
        bool receiverShapeOk = IsFormatAsReceiverShapeValid(methodName, shape, receiverType, receiverExpr);
        CallArgument? columnsArg = BindFormatAsExtraArgs(methodName, extraArgs);

        IReadOnlyList<string>? fullFields = shape == FormatAsShape.Array
            ? GetArrayElementFieldNames(receiverExpr)
            : GetStructFieldNames(receiverExpr);

        IReadOnlyList<string>? finalColumns = fullFields;
        if (columnsArg is not null) {
            finalColumns = ResolveExplicitColumns(columnsArg, fullFields);
        } else if (receiverShapeOk && fullFields is null) {
            EmitError(ErrorCatalog.E0004,
                $"'formatAs.{methodName}' cannot determine its columns at compile time from this argument. " +
                "Use a directly-typed array/struct value, or select 'columns:' explicitly.",
                receiverExpr.Range);
        }

        node.ResolvedFormatAsColumns = finalColumns ?? [];
        // A formatAs.table/list/csv call renders to string — persist it for GetExprType
        // (D-362) so the result can be used as a string-concat operand without falling to
        // the Unknown→Int arithmetic default.
        node.ResolvedReturnType = GrobType.String;
        return GrobType.String;
    }

    /// <summary>
    /// Validates an explicit <c>columns: [...]</c> selection against the receiver's full
    /// derived field list, in the order written. A non-literal array (a variable, a call
    /// result) stays permissive and keeps the full list — v1 only validates the literal
    /// case, since that is the only one knowable at this call site. An unrecognised name
    /// reuses E0004 (the selection cannot be satisfied by the receiver's actual shape).
    /// </summary>
    /// <summary>
    /// Validates a <c>formatAs</c> receiver's shape (argument-type-mismatch, E0004) — an
    /// array for <c>table</c>/<c>csv</c>, a struct/anon-struct value for <c>list</c>.
    /// <see cref="GrobType.Error"/>/<see cref="GrobType.Unknown"/> stay permissive. Extracted
    /// from <see cref="ResolveFormatAsCall"/> to keep its cognitive complexity under the
    /// analyser bar.
    /// </summary>
    private bool IsFormatAsReceiverShapeValid(
            string methodName, FormatAsShape shape, GrobType receiverType, Expression receiverExpr) {
        bool ok = receiverType is GrobType.Error or GrobType.Unknown ||
            (shape == FormatAsShape.Array
                ? receiverType == GrobType.Array
                : receiverType is GrobType.Struct or GrobType.AnonStruct);
        if (!ok) {
            string expected = shape == FormatAsShape.Array ? "an array" : "a struct value";
            EmitError(ErrorCatalog.E0004,
                $"'formatAs.{methodName}' expects {expected}, but the argument has type '{TypeName(receiverType)}'.",
                receiverExpr.Range);
        }
        return ok;
    }

    /// <summary>
    /// Visits and binds a <c>formatAs</c> call's arguments beyond the receiver: <c>columns:</c>
    /// (<c>table</c> only) selects/reorders the derived field list; any other extra
    /// argument is a call-shape error (E0011). Extracted from <see cref="ResolveFormatAsCall"/>
    /// to keep its cognitive complexity under the analyser bar.
    /// </summary>
    private CallArgument? BindFormatAsExtraArgs(string methodName, IReadOnlyList<CallArgument> extraArgs) {
        CallArgument? columnsArg = null;
        foreach (CallArgument arg in extraArgs) {
            Visit(arg.Value);
            if (arg.Name == "columns" && methodName == "table") {
                columnsArg = arg;
            } else {
                EmitError(ErrorCatalog.E0011,
                    arg.Name is not null
                        ? $"'formatAs.{methodName}' has no argument named '{arg.Name}'."
                        : $"'formatAs.{methodName}' does not accept a second positional argument.",
                    arg.Range);
            }
        }
        return columnsArg;
    }

    private IReadOnlyList<string>? ResolveExplicitColumns(CallArgument columnsArg, IReadOnlyList<string>? fullFields) {
        if (columnsArg.Value is not ArrayLiteralExpr arrayLit) return fullFields;

        // Explicit .Where filter over the literal elements that actually resolve to a
        // compile-time string (CodeQL cs/linq/missed-where — the prior foreach's leading
        // 'if (...) continue;' was an implicit filter).
        var literalNames = arrayLit.Elements
            .Select(element => (Element: element, Ok: TryGetGuidParseLiteralValue(element, out string name, out _), Name: name))
            .Where(entry => entry.Ok);

        var selected = new List<string>(arrayLit.Elements.Count);
        foreach ((Expression element, _, string name) in literalNames) {
            if (fullFields is not null && !fullFields.Contains(name)) {
                EmitError(ErrorCatalog.E0004,
                    $"'columns' names '{name}', which is not a field of the table's element type.",
                    element.Range);
                continue;
            }
            selected.Add(name);
        }
        return selected;
    }

    /// <summary>
    /// Derives the ordered field-name list for a <c>formatAs.list</c> single-item receiver:
    /// a literal anonymous-struct's own field order, or a named struct's registered field
    /// order (via <see cref="GetStructTypeName"/>, reused unchanged from the existing
    /// scalar struct-field-access machinery). <see langword="null"/> when the shape cannot
    /// be determined statically.
    /// </summary>
    private IReadOnlyList<string>? GetStructFieldNames(Expression scalarExpr) {
        if (TryGetAnonStructLiteral(scalarExpr) is AnonStructExpr anon) {
            return anon.Fields.Select(f => f.Name).ToList();
        }
        // An indexed array element (items[0].formatAs.list()) shares its array's element
        // shape — peek the array itself via GetArrayElementFieldNames rather than the
        // (non-existent) type name of an IndexExpr.
        if (scalarExpr is IndexExpr index) {
            return GetArrayElementFieldNames(index.Target);
        }
        string? typeName = GetStructTypeName(scalarExpr);
        return typeName is not null ? TryGetTypeInfo(typeName)?.Fields.Select(f => f.Name).ToList() : null;
    }

    /// <summary>
    /// Derives the ordered field-name list for a <c>formatAs.table</c>/<c>csv</c> array
    /// receiver by pattern-matching the argument expression's own shape — a local,
    /// formatAs-scoped peek. Handles: an array literal (from its first element's shape); a
    /// <c>.select(lambda)</c> result (from the lambda body's returned expression — reusing
    /// <see cref="GetStructFieldNames"/> directly against that expression node, since
    /// <c>AnonStructExpr.SynthesisedTypeName</c>/field list is already set by the time the
    /// lambda body was visited); a <c>.filter(...)</c>/<c>.sort(...)</c> result
    /// (pass-through — neither changes element shape, so recurses into their own receiver);
    /// and an identifier bound to a <c>T[]</c>-annotated parameter or a <c>:=</c>-inferred
    /// local (via <see cref="Symbol.ArrayDescriptor"/>, D-351, or the declaration's
    /// annotation/initialiser). <see langword="null"/> when none of these shapes match.
    /// </summary>
    private IReadOnlyList<string>? GetArrayElementFieldNames(Expression arrayExpr) {
        switch (arrayExpr) {
            case ArrayLiteralExpr { Elements: [var first, ..] }:
                return GetStructFieldNames(first);

            case CallExpr { Callee: MemberAccessExpr { Member: "select" } } call
                    when call.Arguments is [{ Value: LambdaExpr { Body: LambdaExpressionBody body } }, ..]:
                return GetStructFieldNames(body.Expression);

            case CallExpr { Callee: MemberAccessExpr { Member: "filter" or "sort" } passThrough }:
                return GetArrayElementFieldNames(passThrough.Target);

            case IdentifierExpr id:
                return LookupSymbol(id.Name) is { ArrayDescriptor.ElementNamedTypeName: string elementName }
                    ? TryGetTypeInfo(elementName)?.Fields.Select(f => f.Name).ToList()
                    : GetArrayElementFieldNamesFromDecl(id.Declaration);

            default:
                return null;
        }
    }

    /// <summary>
    /// Falls back to a <c>:=</c>-inferred array local's declaration (no <see
    /// cref="Symbol.ArrayDescriptor"/> match — a locally-declared struct array whose
    /// element name resolution reaches this method some other way): an explicit
    /// <c>T[]</c> annotation names the element type directly, otherwise the initialiser
    /// expression is peeked the same way <see cref="GetArrayElementFieldNames"/> peeks any
    /// other array expression.
    /// </summary>
    private IReadOnlyList<string>? GetArrayElementFieldNamesFromDecl(AstNode? decl) {
        (TypeRef? annotation, Expression? init) = decl switch {
            ReadonlyDecl ro => (ro.AnnotatedType, ro.Value),
            VarDeclStmt vd => (vd.AnnotatedType, vd.Initializer),
            _ => (null, null),
        };
        if (annotation is ArrayTypeRef arrayAnnotation) {
            string? elementName = TryGetNamedStructTypeName(arrayAnnotation.ElementType);
            if (elementName is not null) return TryGetTypeInfo(elementName)?.Fields.Select(f => f.Name).ToList();
        }
        return init is not null ? GetArrayElementFieldNames(init) : null;
    }

    /// <summary>
    /// Peeks whether <paramref name="expr"/> is (or, for a <c>:=</c>-inferred local,
    /// resolves to) an anonymous-struct literal directly — the node itself, so its field
    /// order (<see cref="AnonStructExpr.Fields"/>, source order) is read straight off the
    /// AST rather than re-derived from <see cref="AnonStructExpr.SynthesisedTypeName"/>'s
    /// sorted canonical signature, which does not preserve source order.
    /// </summary>
    private static AnonStructExpr? TryGetAnonStructLiteral(Expression expr) => expr switch {
        AnonStructExpr anon => anon,
        IdentifierExpr id => id.Declaration switch {
            ReadonlyDecl ro => ro.Value as AnonStructExpr,
            VarDeclStmt vd => vd.Initializer as AnonStructExpr,
            _ => null,
        },
        // D-404 bonus fix: the NilCoalesce/ternary/switch arms every other pinned
        // side-channel helper already carries (GetStructTypeName's identical set) —
        // first-non-null in source order, recursing rather than special-casing an
        // identifier branch further.
        BinaryExpr { Operator: BinaryOperator.NilCoalesce } binary =>
            TryGetAnonStructLiteral(binary.Left) ?? TryGetAnonStructLiteral(binary.Right),
        TernaryExpr t => TryGetAnonStructLiteral(t.Then) ?? TryGetAnonStructLiteral(t.Else),
        SwitchExprNode sw => sw.Arms.Select(a => TryGetAnonStructLiteral(a.Result)).FirstOrDefault(d => d is not null),
        _ => null,
    };

    // -----------------------------------------------------------------------
    // print() / exit() (D-381).
    // -----------------------------------------------------------------------

    /// <summary>
    /// Validates a <c>print(...)</c>/<c>exit(...)</c> call. Neither builtin has any runtime
    /// representation outside the dedicated <c>Print</c>/<c>Exit</c> opcodes
    /// <c>Compiler.Statements.cs</c>'s <c>VisitExpressionStmt</c> emits for the exact
    /// bare-statement shape it recognises structurally (the same name and arity checked
    /// here) — any other use previously fell through to a generic global lookup for a
    /// global that was never defined, crashing the VM at runtime with a confusing
    /// "Undefined global" fault instead of a compile error. Arity reuses <see
    /// cref="ErrorCatalog.E0003"/>, mirroring <see cref="CheckInputCall"/>'s shape for the
    /// other no-namespace-native builtin — checked first and independently of the
    /// value-position check below, so a malformed call in statement position (<c>print()</c>
    /// with no argument) gets the arity diagnostic, not a spurious value-position one. A
    /// non-statement-position use — a call whose result is consumed, or (via <see
    /// cref="VisitIdentifier"/>) a bare reference with no call at all — is <see
    /// cref="ErrorCatalog.E1004"/>, the same code the namespace-as-value arm there already
    /// uses for the identical shape of mistake: a compile-time-only construct referenced
    /// where a value is expected. An <c>exit</c> argument that is not an <c>int</c> is <see
    /// cref="ErrorCatalog.E0004"/> (<see cref="CheckExitArgumentType"/>, R-92), reported
    /// alongside the value-position diagnostic when both apply, as the arity one is.
    /// </summary>
    private GrobType CheckPrintExitCall(
            CallExpr node, IdentifierExpr callee, GrobType[] argTypes, bool isStatementPositionCall) {
        string name = callee.Name;
        // print and exit record no parameter names (D-447 Decision 2): a name is refused
        // and replaces the arity diagnostic, which would count it as a second root cause.
        bool namesRefused = RefuseNamedArgumentsTo(node, name);
        bool arityOk = name == "print" ? argTypes.Length == 1 : argTypes.Length <= 1;
        if (!namesRefused && !arityOk) {
            string expected = name == "print" ? "1 argument" : "0 or 1 arguments";
            EmitError(ErrorCatalog.E0003,
                $"'{name}' expects {expected}, but {argTypes.Length} were supplied.",
                node.Range);
        }

        if (name == "exit" && !namesRefused && arityOk && argTypes.Length == 1) {
            CheckExitArgumentType(node, argTypes[0]);
        }

        if (!isStatementPositionCall) {
            EmitError(ErrorCatalog.E1004,
                $"'{name}(...)' cannot be used as a value; it is only valid as a standalone statement.",
                node.Range);
            return GrobType.Error;
        }

        node.IsVoidReturn = true;
        return GrobType.Unknown;
    }

    /// <summary>
    /// <c>exit</c>'s one parameter is an <c>int</c> (R-92, D-468): any other argument type is
    /// <see cref="ErrorCatalog.E0004"/> at the argument, in <see cref="CheckInputCall"/>'s
    /// wording, instead of the VM's kind-mismatch fault when the <c>Exit</c> opcode pops it.
    /// An <see cref="GrobType.Error"/> argument is suppressed (one diagnostic per root cause)
    /// and an <see cref="GrobType.Unknown"/> one is accepted, as member-method checks accept
    /// it. <c>int?</c> is refused like any <c>int</c> parameter; a narrowed one is <c>int</c>.
    /// </summary>
    private void CheckExitArgumentType(CallExpr node, GrobType argType) {
        if (argType == GrobType.Error || argType == GrobType.Unknown) return;
        if (TypesAreAssignable(argType, GrobType.Int)) return;
        EmitError(ErrorCatalog.E0004,
            $"Argument 1 to 'exit' has type '{TypeName(argType)}', which is not assignable to parameter of type 'int'.",
            node.Arguments[0].Value.Range);
    }

    // -----------------------------------------------------------------------
    // input() — the one no-namespace native validated here (Sprint 8 Increment C).
    // -----------------------------------------------------------------------

    /// <summary>
    /// Validates an <c>input()</c> call, the one built-in with a signature (D-447
    /// Decision 1): its one parameter, <c>prompt</c>, has the default <c>""</c>, so it
    /// binds by name on the same <see cref="ArgumentBinder"/> as every native (E0008,
    /// E0010 and E0011, native wording), then takes 0 or 1 arguments (E0003 outside that
    /// range), and a supplied prompt must be (or widen to) <c>string</c> (E0004). The
    /// signature is read from the catalogue's registration (<c>IoPlugin</c>), so the
    /// parameter's name and default have one source. A clean binding is handed to the
    /// compiler on <see cref="CallExpr.ResolvedBinding"/>, so an omitted prompt is the
    /// ordinary default fill (D-344). Always resolves to <c>string</c>, the runtime
    /// native's own return type, even on an error, so a caller's own annotation mismatch
    /// is not double-reported.
    /// </summary>
    private GrobType CheckInputCall(CallExpr node, GrobType[] argTypes) {
        // input() always resolves to string — persist it for GetExprType (D-362) on both
        // the error and success returns below, so `input() + "x"` selects Concat rather
        // than falling to the Unknown→Int arithmetic default.
        node.ResolvedReturnType = GrobType.String;
        FunctionSignature signature = InputSignature();
        ArgumentBinding binding = ArgumentBinder.Bind(node.Arguments, new SignatureParameters(signature));
        if (ReportBindingProblems(node, binding, BindingWording.ForNative("input"))) return GrobType.String;

        if (binding.TooManyPositionals) {
            EmitError(ErrorCatalog.E0003,
                $"'input' expects 0 or 1 arguments, but {argTypes.Length} were supplied.",
                node.Range);
            return GrobType.String;
        }

        int a = binding.SlotArgument[0];
        if (a != ArgumentBinder.Unbound && argTypes[a] != GrobType.Error &&
                !TypesAreAssignable(argTypes[a], GrobType.String)) {
            EmitError(ErrorCatalog.E0004,
                $"Argument {a + 1} to 'input' has type '{TypeName(argTypes[a])}', which is not assignable to parameter of type 'string'.",
                node.Arguments[a].Value.Range);
        }

        node.ResolvedBinding = BoundArguments(binding, new bool[1], signature);
        return GrobType.String;
    }

    /// <summary>
    /// <c>input</c>'s registered signature. The checker registers <c>input</c> as a
    /// built-in name unconditionally, so a catalogue without the <c>io</c> plugin that
    /// registers it is a host misconfiguration, not a user error.
    /// </summary>
    private FunctionSignature InputSignature() =>
        _catalogue.TryGetBuiltin("input", out NativeEntry? entry)
            ? entry.Signature
            : throw new GrobInternalException("The native catalogue registers no 'input' built-in; the io plugin supplies its signature.");

    /// <summary>
    /// Validates a namespace-native call under the D-113 calling convention, on the same
    /// <see cref="ArgumentBinder"/> as a script function (D-446 Decisions 1 and 2): the
    /// binding diagnostics (E0008 to E0011, native wording), then arity (E0003) and
    /// per-argument assignability (E0004, at the argument's location) on the bound set. A
    /// clean binding is handed to the compiler on <see cref="CallExpr.ResolvedBinding"/>,
    /// each skipped or omitted default carried as its signature constant (D-358), so the
    /// native always receives its full fixed arity in parameter order. A variadic native
    /// binds only to check its arguments: its tail has no default and cannot be named, so
    /// every argument of a clean call is positional and it keeps positional emission. An
    /// already-errored argument is suppressed to keep one diagnostic per root cause.
    /// Returns <see langword="false"/> when the call failed to bind or its arity is wrong,
    /// so the caller skips any check that reads an argument by its written position.
    /// </summary>
    private bool CheckNativeCall(CallExpr node, string namespaceName, string memberName,
            FunctionSignature signature, GrobType[] argTypes) {
        var parameters = new SignatureParameters(signature);
        ArgumentBinding binding = ArgumentBinder.Bind(node.Arguments, parameters);
        BindingWording callee = BindingWording.ForNative($"{namespaceName}.{memberName}");
        if (ReportBindingProblems(node, binding, callee)) return false;

        // A variadic tail has no default, so a call short of its minimum leaves it (or a
        // fixed parameter before it) unbound: named here, on every path alike.
        if (binding.MissingRequired) {
            EmitMissingRequiredError(node, callee, parameters, binding);
            return false;
        }

        if (signature.IsVariadic) {
            CheckVariadicNativeCall(node, namespaceName, memberName, signature, argTypes);
            return true;
        }

        if (binding.TooManyPositionals) {
            int fullArity = signature.Parameters.Count;
            int requiredCount = signature.RequiredArgumentCount;
            string suppliedVerb = argTypes.Length == 1 ? "was" : "were";
            string expectedPhrase = requiredCount == fullArity
                ? $"{fullArity} {Plural(fullArity, ArgumentNoun)}"
                : $"between {requiredCount} and {fullArity} {ArgumentNoun}s";
            EmitError(ErrorCatalog.E0003,
                $"'{namespaceName}.{memberName}' expects {expectedPhrase}, but {argTypes.Length} {suppliedVerb} supplied.",
                node.Range);
            return false;
        }

        // E0004 numbers an argument by its written position, which is where its range
        // points; for an all-positional call that is also its parameter position.
        var widen = new bool[binding.SlotArgument.Count];
        for (int p = 0; p < binding.SlotArgument.Count; p++) {
            int a = binding.SlotArgument[p];
            if (a == ArgumentBinder.Unbound) continue;
            SignatureType.Concrete parameterType = ParameterTypeAt(signature, p);
            CheckNativeArgumentType(node, namespaceName, memberName, argTypes, a, parameterType);
            widen[p] = Widens(argTypes[a], parameterType.Type);
        }

        node.ResolvedBinding = BoundArguments(binding, widen, signature);
        return true;
    }

    /// <summary>
    /// The concrete type of parameter <paramref name="index"/>. Safe after
    /// <see cref="RequireNonGeneric"/>: a non-generic signature references no type
    /// parameter, so every parameter type is a <see cref="SignatureType.Concrete"/>.
    /// </summary>
    private static SignatureType.Concrete ParameterTypeAt(FunctionSignature signature, int index) =>
        (SignatureType.Concrete)signature.Parameters[index].Type;

    /// <summary>
    /// The type-parameter fence (D-426 Decision 4): the checker cannot yet substitute a
    /// type parameter or check its constraint, so a signature declaring one is a host
    /// misconfiguration, not a user error, until the <c>mapAs&lt;T&gt;</c> increment.
    /// </summary>
    private static void RequireNonGeneric(FunctionSignature signature) {
        if (signature.IsGeneric) {
            throw new GrobInternalException(
                $"FunctionSignature '{signature.Name}' declares type parameters; substitution and constraint checking arrive with the mapAs<T> increment.");
        }
    }

    /// <summary>
    /// Validates a native member call whose tail is variadic (<c>path.join</c>,
    /// <c>guid.newV5</c>): the fixed prefix is checked exactly as
    /// <see cref="CheckNativeCall"/> does, then every further argument is checked against
    /// the variadic parameter's element type instead of a fixed per-slot type. The tail's
    /// minimum of one argument (gate report F9) is enforced before this, by the binder's
    /// missing-required check: the tail has no default.
    /// </summary>
    private void CheckVariadicNativeCall(CallExpr node, string namespaceName, string memberName,
            FunctionSignature signature, GrobType[] argTypes) {
        int fixedCount = signature.Parameters.Count - 1;
        for (int i = 0; i < fixedCount; i++) {
            CheckNativeArgumentType(node, namespaceName, memberName, argTypes, i, ParameterTypeAt(signature, i));
        }

        SignatureType.Concrete variadicType = ParameterTypeAt(signature, fixedCount);
        for (int i = fixedCount; i < argTypes.Length; i++)
            CheckNativeArgumentType(node, namespaceName, memberName, argTypes, i, variadicType);
    }

    /// <summary>
    /// Checks one native-call argument against <paramref name="target"/> (E0004, at
    /// the argument's own location), with cascade suppression for an already-errored
    /// argument. Shared by <see cref="CheckNativeCall"/>'s fixed-arity loop and
    /// <see cref="CheckVariadicNativeCall"/>'s fixed-prefix and variadic-tail loops, so
    /// the assignability check, cascade suppression and error format stay in one place.
    /// </summary>
    private void CheckNativeArgumentType(CallExpr node, string namespaceName, string memberName,
            GrobType[] argTypes, int index, SignatureType.Concrete target) {
        if (argTypes[index] == GrobType.Error) return; // cascade suppression
        GrobType targetType = target.Type;
        string? targetNamedTypeName = target.NamedTypeName;
        Expression argExpr = node.Arguments[index].Value;
        bool compatible = TypesAreAssignable(argTypes[index], targetType);
        // Struct nominal identity — see IsStructNominalMismatch's doc comment. guid.newV5's
        // namespace parameter is the native argument this most commonly guards today, but
        // the check is general across any named struct target.
        if (compatible && targetNamedTypeName is not null &&
                IsStructNominalMismatch(targetType, targetNamedTypeName, argExpr)) {
            compatible = false;
        }
        if (!compatible) {
            EmitError(ErrorCatalog.E0004,
                $"Argument {index + 1} to '{namespaceName}.{memberName}' has type '{TypeName(argTypes[index])}', which is not assignable to parameter of type '{TypeName(targetType)}'.",
                argExpr.Range);
        }
    }

    /// <summary>
    /// Compile-time literal validation for <c>guid.parse(s)</c> (D-149): when the sole
    /// argument is a plain string literal — either a hole-free
    /// <see cref="InterpolatedStringExpr"/> (the same "is this actually a literal" test
    /// the constant folder in <c>Compiler.cs</c> uses) or a <see cref="RawStringLiteralExpr"/>
    /// (backtick string; CodeRabbit review, PR #133 — the raw form is a compile-time
    /// literal too and was previously left unchecked) — and its value is not a parseable
    /// GUID, emits <see cref="ErrorCatalog.E0601"/> instead of leaving the malformed
    /// literal to fail at runtime. A non-literal argument (a variable, a call result, a
    /// genuinely interpolated string, …) is unaffected — it stays on the ordinary runtime
    /// <c>ParseError</c> (E5701) path, since its value cannot be known at compile time.
    /// </summary>
    private void CheckGuidParseLiteral(CallExpr node, string namespaceName, string memberName) {
        if (namespaceName != "guid" || memberName != "parse") return;
        if (node.Arguments.Count != 1) return; // arity mismatch already reported by CheckNativeCall
        if (!TryGetGuidParseLiteralValue(node.Arguments[0].Value, out string value, out SourceRange literalRange)) {
            return;
        }
        if (Guid.TryParse(value, out _)) return;

        EmitError(ErrorCatalog.E0601,
            $"'{value}' is not a valid guid literal.",
            literalRange);
    }

    /// <summary>
    /// Extracts the literal string value of <paramref name="argument"/> when it is a
    /// compile-time string literal — a hole-free <see cref="InterpolatedStringExpr"/> or
    /// a <see cref="RawStringLiteralExpr"/> — and <see langword="false"/> for anything
    /// else (a variable, a call result, a genuinely interpolated string).
    /// </summary>
    private static bool TryGetGuidParseLiteralValue(Expression argument, out string value, out SourceRange range) {
        switch (argument) {
            case InterpolatedStringExpr { Parts: var parts } interpolated when parts.All(p => p is StringTextPart):
                value = string.Concat(parts.OfType<StringTextPart>().Select(p => p.Text));
                range = interpolated.Range;
                return true;
            case RawStringLiteralExpr raw:
                value = raw.Value;
                range = raw.Range;
                return true;
            default:
                value = string.Empty;
                range = argument.Range;
                return false;
        }
    }

    // Looks up node.Member in the user type registry and annotates the node. Written as
    // guard clauses (rather than nested ifs) to keep VisitMemberAccess under the cognitive
    // complexity bar. An unresolvable type name or registry miss is permissive (Unknown);
    // a resolved type with no such member is the hard error E1002.
    private GrobType ResolveStructFieldAccess(MemberAccessExpr node) {
        string? typeName = GetStructTypeName(node.Target);
        if (typeName is null) return GrobType.Unknown;

        UserTypeInfo? typeInfo = TryGetTypeInfo(typeName);
        if (typeInfo is null) return GrobType.Unknown;

        ResolvedFieldInfo? field = typeInfo.Fields.FirstOrDefault(f => f.Name == node.Member);
        if (field is null) {
            return EmitErrorAndReturn(ErrorCatalog.E1002,
                $"Type '{typeName}' has no member '{node.Member}'.",
                node.Range);
        }

        node.ResolvedFieldType = field.Kind;
        node.ResolvedStructTypeName = field.NamedTypeName;
        if (field.FunctionDescriptor is { } functionDescriptor) {
            _memberAccessFunctionDescriptors[node] = functionDescriptor;
        }
        return field.Kind;
    }

    /// <summary>
    /// Resolves a bare instance-property access on a named type (D-356, D-426) —
    /// e.g. <c>id.version</c>, <c>d.year</c>. Method-family members are resolved only
    /// via a call (<see cref="ValidateNamedTypeMethodCall"/>) — mirrors how a bare array
    /// higher-order-method reference (<c>arr.filter</c>, no call) is not specially
    /// resolved here either.
    /// </summary>
    private GrobType ResolveNamedTypePropertyAccess(MemberAccessExpr node, NamedTypeSurface namedType) {
        if (namedType.Properties.TryGetValue(node.Member, out NamedTypePropertyBinding? property)) {
            GrobType propertyType = property.Signature.Type.Type;
            node.ResolvedFieldType = propertyType;
            if (NativeArrayDescriptor(property.Signature.Type) is { } descriptor) {
                _memberAccessArrayDescriptors[node] = descriptor;
            }
            return propertyType;
        }

        // A bare unrecognised member must not survive as Unknown — it would otherwise
        // reach the VM, which has no dispatch for it and throws an internal exception
        // rather than failing cleanly (CodeRabbit review, PR #133). Matches how an
        // unrecognised method call is already rejected (ValidateNamedTypeMethodCall) and
        // how a user struct's unknown field is rejected (ResolveStructFieldAccess).
        return EmitErrorAndReturn(ErrorCatalog.E1002,
            $"Type '{namedType.Definition.Name}' has no member '{node.Member}'.",
            node.Range);
    }

    /// <summary>
    /// Resolves a bare (non-call) property access on a primitive receiver (D-066,
    /// <c>string</c> first), the primitive analogue of
    /// <see cref="ResolveNamedTypePropertyAccess"/>. Consults <c>surface.Properties</c>
    /// only — a method name accessed without a call (<c>s.trim</c>, no parens) is not a
    /// property and stays <see cref="ErrorCatalog.E1002"/>, matching the named-type
    /// precedent exactly. Sets <see cref="MemberAccessExpr.ResolvedPrimitiveNativeName"/>
    /// so the compiler rewrites the access to the qualified native, receiver as its sole
    /// argument.
    /// </summary>
    private GrobType ResolvePrimitiveMemberPropertyAccess(MemberAccessExpr node, PrimitiveMemberSurface surface) {
        if (surface.Properties.TryGetValue(node.Member, out PrimitivePropertyEntry? property)) {
            GrobType type = property.Signature.Type.Type;
            node.ResolvedFieldType = type;
            node.ResolvedPrimitiveNativeName = property.QualifiedNativeName;
            // R-104, D-469: a primitive's property is computed by a native, so an assignment
            // to it is E0204.
            _builtInPropertyReceivers[node] = TypeName(surface.Receiver);
            return type;
        }

        return EmitErrorAndReturn(ErrorCatalog.E1002,
            $"Type '{TypeName(surface.Receiver)}' has no member '{node.Member}'.",
            node.Range);
    }

    private string? GetStructTypeName(Expression target) => target switch {
        StructConstructionExpr sc => sc.TypeName,
        AnonStructExpr anon => anon.SynthesisedTypeName,
        // A struct-typed parameter carries its name on the symbol (ResolveSignatureType,
        // Sprint 6 close) since its DeclarationNode is the owning FnDecl, not a Parameter
        // (Parameter is not an AstNode) — GetStructTypeNameFromDecl cannot recover it from
        // the declaration node alone. `:=`-inferred locals still resolve via that path.
        IdentifierExpr id => LookupSymbol(id.Name)?.NamedStructTypeName ?? GetStructTypeNameFromDecl(id.Declaration),
        MemberAccessExpr ma => ma.ResolvedStructTypeName,
        // A direct struct-returning call not yet stored in a binding (date.now() <
        // date.today(), or d.addDays(1) < d2) — _callResultStructNames is already
        // populated by the time this runs: Visit(target) (VisitCall) always precedes
        // the caller's own GetStructTypeName consultation, in every call site (D-355 —
        // CodeRabbit review PR #143 reported this for date; generalised here since the
        // same gap silently affected every struct-returning call, guid included).
        CallExpr call => _callResultStructNames.GetValueOrDefault(call),
        // D-440: an indexed array element (ps[0].x, matches[0].value) takes the element's
        // named type from the array's descriptor, so its members resolve and an unknown one
        // is E1002 instead of passing as Unknown.
        IndexExpr idx => _indexElementStructNames.GetValueOrDefault(idx),
        RegexLiteralExpr => RegexLayout.RegexTypeName,
        GroupingExpr g => GetStructTypeName(g.Inner),
        // D-403: mirrors ArrayDescriptorOf's/MapDescriptorOf's identical NilCoalesce arm
        // exactly — a '??'-unwrapped nullable named-type value (g1 ?? g2) must keep its
        // struct-type identity, so a method call on the grouped result
        // ((g1 ?? g2).toString()) still dispatches through the catalogue's named type
        // instead of falling back to Unknown.
        BinaryExpr { Operator: BinaryOperator.NilCoalesce } binary =>
            GetStructTypeName(binary.Left) ?? GetStructTypeName(binary.Right),
        // D-404: the ternary/switch-expression twin of the NilCoalesce arm above — see
        // ExpressionDescriptor's identical arm (TypeChecker.cs) for the full rationale.
        TernaryExpr t => GetStructTypeName(t.Then) ?? GetStructTypeName(t.Else),
        SwitchExprNode sw => sw.Arms.Select(a => GetStructTypeName(a.Result)).FirstOrDefault(d => d is not null),
        _ => null
    };

    // Reached when targetType is Struct/AnonStruct and the identifier's symbol carried no
    // NamedStructTypeName (i.e. a `:=`/`readonly` local, not a struct-typed parameter —
    // see GetStructTypeName) — the binding was initialised from a StructConstructionExpr,
    // an AnonStructExpr, a call returning a struct type, or has a user-defined annotation.
    private string? GetStructTypeNameFromDecl(AstNode? decl) => decl switch {
        ReadonlyDecl ro => ExtractFromBinding(ro.AnnotatedType, ro.Value),
        VarDeclStmt vd => ExtractFromBinding(vd.AnnotatedType, vd.Initializer),
        _ => null
    };

    private string? ExtractFromBinding(TypeRef? annotation, Expression? init) =>
        annotation is not null
            ? ExtractStructName(annotation)
            : init switch {
                StructConstructionExpr sc => sc.TypeName,
                AnonStructExpr anon => anon.SynthesisedTypeName,
                // A struct-returning call (box := makeBox()) — the name was recorded by
                // VisitCall via ResolveSignatureType (Sprint 6 close).
                CallExpr call => _callResultStructNames.GetValueOrDefault(call),
                // An indexed array element (m := matches[0]), D-440.
                IndexExpr idx => GetStructTypeName(idx),
                RegexLiteralExpr => RegexLayout.RegexTypeName,
                // A parenthesised initialiser (r := (/a/)) has the type of what it wraps.
                GroupingExpr grouping => ExtractFromBinding(null, grouping.Inner),
                _ => null,
            };

    // Only called via the Struct/NullableStruct resolution path, where the TypeRef
    // is always a user-defined type annotation — never Array ("[]"), Function ("fn"),
    // or a builtin name. The downstream TryGet call handles any non-registered name
    // by returning null and falling through to GrobType.Unknown.
    private static string ExtractStructName(TypeRef tr) => tr.Name;

    /// <inheritdoc/>
    /// <remarks>
    /// Resolves to the receiver's element type (D-351) via <see cref="ArrayDescriptorOf"/>,
    /// which already handles a chained target (<c>matrix[r][c]</c>, D-112) by recursing
    /// into <see cref="ArrayTypeDescriptor.ElementArrayDescriptor"/> for a nested
    /// <c>IndexExpr</c>. A map receiver with a known value type (Sprint 9 Increment C0b-1,
    /// via <see cref="MapDescriptorOf"/>) resolves to the <em>nullable</em> widening of its
    /// value kind — <c>m[key] → V?</c>, nil when the key is absent, per the type registry —
    /// unlike an array read, which is never wrapped nullable by the indexer itself. A target
    /// whose element/value type could not be determined (an unresolved map, or any other
    /// receiver) stays <see cref="GrobType.Unknown"/>.
    /// <para>
    /// §3.1.1 does not extend to <c>IndexExpr</c> (D-348) — no <c>ResolvedType</c>/
    /// <c>Declaration</c> is set here. This method's return value (the expression's static
    /// type, nullable for a map) is deliberately not what is stashed on
    /// <see cref="IndexExpr.ElementType"/> (Sprint 9 Increment A4, D-359): that field feeds
    /// the compiler's <c>GetExprType</c>, which needs the flat runtime category
    /// (<c>Int</c>/<c>Float</c>/<c>String</c>/...) for typed-opcode selection in the
    /// evaluate-once compound-assignment/increment lowering, not a static nullable
    /// distinction — mirroring how an already-nullable array element (<c>int?[]</c>) has
    /// always stashed its flat <see cref="ArrayTypeDescriptor.ElementKind"/> unchanged. A map
    /// element therefore stashes its unwrapped <c>V</c> on the node while returning <c>V?</c>
    /// to its caller.
    /// </para>
    /// </remarks>
    public override GrobType VisitIndex(IndexExpr node) {
        GrobType receiverType = Visit(node.Target);
        GrobType indexType = Visit(node.Index);

        // D-473: a receiver with no index (E0018) or one that may be nil (E0101) resolves to
        // Error, so the assignment and operator checks above it report nothing more.
        if (!CheckIndexReceiver(node, receiverType)) {
            node.ElementType = GrobType.Unknown;
            return GrobType.Error;
        }
        if (receiverType is GrobType.Array or GrobType.Map) CheckIndexType(node, receiverType, indexType);

        ArrayTypeDescriptor? arrayDescriptor = ArrayDescriptorOf(node.Target);
        if (arrayDescriptor is not null) {
            node.ElementType = arrayDescriptor.ElementKind;
            if (arrayDescriptor.ElementNamedTypeName is { } elementName) _indexElementStructNames[node] = elementName;
            return arrayDescriptor.ElementKind;
        }

        MapTypeDescriptor? mapDescriptor = MapDescriptorOf(node.Target);
        if (mapDescriptor is not null) {
            node.ElementType = mapDescriptor.ValueKind;
            if (mapDescriptor.ValueNamedTypeName is { } valueName) _indexElementStructNames[node] = valueName;
            return MapValueResultType(mapDescriptor);
        }

        node.ElementType = GrobType.Unknown;
        return GrobType.Unknown;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Resolves to <see cref="GrobType.Array"/> so a <c>for...in</c> subject can be
    /// recognised as iterable, and infers the element-type descriptor (D-351) from the
    /// elements — stored in <see cref="_arrayLiteralDescriptors"/>, not returned directly,
    /// mirroring how <see cref="_lambdaDescriptors"/> carries a lambda's structural shape
    /// alongside its flat <see cref="GrobType"/>. Elements are unified pairwise via
    /// <see cref="UnifyArrayElementType"/> (int/float widening, E0001 on a genuine
    /// mismatch — <c>[1, "a"]</c>). An empty literal infers nothing; its element type
    /// comes from context (an annotation), consistent with §9's empty-literal rule.
    /// <para>
    /// A function element contributes its shape, and an array element its own element
    /// descriptor, to the literal's descriptor (D-463), by one rule at every nesting level,
    /// so the literal's type does not depend on the order of its elements. Each element
    /// gives three things:
    /// </para>
    /// <list type="bullet">
    /// <item>a <em>kind</em>: an element of unknown kind gives no constraint, and leaves the
    /// published element unknown;</item>
    /// <item>a <em>checking constraint</em>: the first shape met at each position, combined
    /// with each later one by <see cref="FunctionTypeDescriptor.Merge"/>; a conflict is one
    /// E0001 at the element that brings it, the running constraint stands and no later
    /// element is compared, as after a flat kind mismatch. An untracked
    /// function, an array of unknown contents and the empty literal <c>[]</c> give none;</item>
    /// <item>a <em>published descriptor</em>, what a read of an element claims: a shape is
    /// published only where every element was checked against it, so an untracked function
    /// leaves the shape untracked and an array of unknown contents leaves the element
    /// unknown;</item>
    /// <item><em>known emptiness</em>: only the empty literal <c>[]</c>, directly or nested in
    /// a literal, is known to hold nothing, so only it takes its siblings' published
    /// descriptor. A binding or call result is not, as it may have been filled since.</item>
    /// </list>
    /// <para>
    /// The constraint is kept in <see cref="_arrayLiteralConstraints"/> beside the published
    /// descriptor, so a literal holding this one checks its siblings against every shape this
    /// one met, at every depth. <see cref="CombineElementContents"/> applies the rule.
    /// </para>
    /// </remarks>
    public override GrobType VisitArrayLiteral(ArrayLiteralExpr node) {
        if (node.Elements.Count == 0) return GrobType.Array;

        GrobType elementKind = GrobType.Unknown;
        string? elementNamedTypeName = null;
        (ArrayTypeDescriptor? Published, ArrayTypeDescriptor? Constraint, bool Conflicted) contents = (null, null, false);
        bool haveFirst = false;

        foreach (Expression element in node.Elements) {
            GrobType elemType = Visit(element);
            if (elemType == GrobType.Error) continue; // cascade suppression

            if (!haveFirst) {
                elementKind = elemType;
                elementNamedTypeName = StructIdentityOf(elemType, element);
                contents = CombineElementContents(contents, elemType, element);
                haveFirst = true;
            } else {
                (elementKind, contents) = FoldArrayElement((elementKind, elementNamedTypeName, contents), elemType, element);
            }
        }

        // An element of an array of functions carries a shape only when its kind is a
        // function's, so an array refused for mixing kinds claims none.
        FunctionTypeDescriptor? publishedShape = elementKind is GrobType.Function or GrobType.NullableFunction
            ? contents.Published?.ElementFunctionDescriptor
            : null;
        _arrayLiteralDescriptors[node] = new ArrayTypeDescriptor(
            elementKind, elementNamedTypeName, contents.Published?.ElementArrayDescriptor, publishedShape);
        // An element of unknown kind gives no constraint, so the constraint keeps the kind the
        // other elements gave it: [u, g] is checked as g's array beside [h].
        GrobType constraintKind = elementKind == GrobType.Unknown && contents.Constraint is { } held
            ? held.ElementKind
            : elementKind;
        _arrayLiteralConstraints[node] = new ArrayTypeDescriptor(
            constraintKind, elementNamedTypeName, contents.Constraint?.ElementArrayDescriptor,
            contents.Constraint?.ElementFunctionDescriptor);
        return GrobType.Array;
    }

    /// <summary>
    /// Folds one array-literal element beyond the first into the running element kind and
    /// contents. The kinds unify (<see cref="UnifyArrayElementType"/>); a matching flat kind
    /// is not sufficient identity for structs, as <c>[A{}, B{}]</c> shares the flat kind
    /// Struct yet differs nominally (D-351), so a struct's name must agree
    /// (<see cref="CheckArrayElementIdentity"/>); and a function's shape or an array's
    /// contents combine (<see cref="CombineElementContents"/>). Any disagreement is one
    /// E0001 and makes the kind <see cref="GrobType.Error"/>, which the flat unify passes
    /// quietly for every later element, so none is compared again, and which an assignment
    /// of the literal does not compare, so the literal reports its first conflict once
    /// (D-464).
    /// </summary>
    private (GrobType Kind, (ArrayTypeDescriptor? Published, ArrayTypeDescriptor? Constraint, bool Conflicted) Contents) FoldArrayElement(
            (GrobType Kind, string? NamedTypeName, (ArrayTypeDescriptor? Published, ArrayTypeDescriptor? Constraint, bool Conflicted) Contents) running,
            GrobType elemType, Expression element) {
        GrobType kind = UnifyArrayElementType(running.Kind, elemType, element.Range);
        if (kind == GrobType.Error || !CheckArrayElementIdentity(kind, running.NamedTypeName, element)) {
            return (GrobType.Error, running.Contents);
        }
        (ArrayTypeDescriptor? Published, ArrayTypeDescriptor? Constraint, bool Conflicted) contents =
            CombineElementContents(running.Contents, elemType, element);
        return (contents.Conflicted ? GrobType.Error : kind, contents);
    }

    /// <summary>
    /// The name an array literal's first element gives the literal's element type: its
    /// struct's name when <paramref name="kind"/> is a struct kind, named or anonymous,
    /// nullable or not, the kinds whose declared name is an identity
    /// (<see cref="GetStructTypeName"/>), and none otherwise (D-464). An annotated scalar
    /// binding names its annotation too ('string', 'int'), which a literal of that element
    /// type does not, so <c>xs := [v]</c> with <c>v: string</c> would refuse
    /// <c>xs = ["k"]</c>.
    /// </summary>
    private string? StructIdentityOf(GrobType kind, Expression element) =>
        kind is GrobType.Struct or GrobType.NullableStruct or GrobType.AnonStruct or GrobType.NullableAnonStruct
            ? GetStructTypeName(element)
            : null;

    /// <summary>
    /// An array descriptor whose element is unknown: what an element of unknown kind, or an
    /// array of unknown contents, leaves a literal's published descriptor holding (D-463).
    /// </summary>
    private static readonly ArrayTypeDescriptor UnknownContents = new(GrobType.Unknown);

    /// <summary>
    /// Folds one element of an array literal into the published descriptor and the checking
    /// constraint of the elements before it, by the rule <see cref="VisitArrayLiteral"/>
    /// sets out (D-463). Both are descriptors of an array holding the elements so far: the
    /// element is wrapped as one, its kind with its shape for a function and its own
    /// contents for an array, so the direct elements and the inner arrays of a nested
    /// literal combine by the same <see cref="TryCombineConstraints"/> and
    /// <see cref="CombinePublished"/>. An element of another kind contributes nothing here,
    /// its kind and struct identity being checked by <see cref="UnifyArrayElementType"/> and
    /// <see cref="CheckArrayElementIdentity"/>. A conflict is E0001 at the element, both
    /// running descriptors stand and <c>Conflicted</c> is set, for which
    /// <see cref="FoldArrayElement"/> makes the literal's element kind
    /// <see cref="GrobType.Error"/>; it is reported once for the literal, as a flat kind
    /// mismatch is, so no later element is compared (D-464).
    /// </summary>
    private (ArrayTypeDescriptor? Published, ArrayTypeDescriptor? Constraint, bool Conflicted) CombineElementContents(
            (ArrayTypeDescriptor? Published, ArrayTypeDescriptor? Constraint, bool Conflicted) running,
            GrobType elemType, Expression element) {
        if (elemType == GrobType.Unknown) return (UnknownContents, running.Constraint, false);
        bool isFunction = elemType is GrobType.Function or GrobType.NullableFunction;
        if (!isFunction && elemType is not (GrobType.Array or GrobType.NullableArray)) return running;
        // After an element of unknown kind the flat unify compares no kinds, so an element of
        // another kind than the constraint's is not compared with it either.
        if (running.Constraint is { } held && held.ElementKind != elemType) return running;

        FunctionTypeDescriptor? shape = isFunction ? ExpressionDescriptor(element) : null;
        ArrayTypeDescriptor constraint = new(elemType, null, isFunction ? null : ArrayConstraintOf(element), shape);
        if (!TryCombineConstraints(running.Constraint, constraint, out ArrayTypeDescriptor? combined)) {
            EmitError(ErrorCatalog.E0001,
                isFunction
                    ? "Array literal elements must share a type; found function types that do not match."
                    : "Array literal elements must share a nested element type.",
                element.Range);
            return running with { Conflicted = true };
        }
        ArrayTypeDescriptor published = new(elemType, null, isFunction ? null : PublishedContentsOf(element), shape);
        return (CombinePublished(running.Published, published), combined, false);
    }

    /// <summary>
    /// Combines two checking constraints (D-463). A side that gives none, absent or of
    /// unknown or error kind, takes the other. Otherwise the kinds must be equal and so must
    /// two struct names, the nested constraints combine in turn and two function shapes by
    /// <see cref="TryCombineShapes"/>. <see langword="false"/> on a conflict.
    /// </summary>
    private static bool TryCombineConstraints(
            ArrayTypeDescriptor? running, ArrayTypeDescriptor? next, out ArrayTypeDescriptor? combined) {
        if (GivesNoConstraint(running)) {
            combined = next;
            return true;
        }
        combined = running;
        if (GivesNoConstraint(next)) return true;
        if (running.ElementKind != next.ElementKind ||
            (running.ElementNamedTypeName is not null && next.ElementNamedTypeName is not null &&
                !string.Equals(running.ElementNamedTypeName, next.ElementNamedTypeName, StringComparison.Ordinal))) {
            return false;
        }
        if (!TryCombineConstraints(running.ElementArrayDescriptor, next.ElementArrayDescriptor, out ArrayTypeDescriptor? nested) ||
            !TryCombineShapes(running.ElementFunctionDescriptor, next.ElementFunctionDescriptor, out FunctionTypeDescriptor? shape)) {
            return false;
        }
        combined = new ArrayTypeDescriptor(
            running.ElementKind, running.ElementNamedTypeName ?? next.ElementNamedTypeName, nested, shape);
        return true;
    }

    private static bool GivesNoConstraint([NotNullWhen(false)] ArrayTypeDescriptor? descriptor) =>
        descriptor is null || descriptor.ElementKind is GrobType.Unknown or GrobType.Error;

    /// <summary>
    /// Combines two function shapes of a checking constraint (D-463): an untracked shape
    /// gives none, so the other is kept, and two tracked shapes combine by
    /// <see cref="FunctionTypeDescriptor.Merge"/>, as a ternary's arms do (D-448 Decision 7),
    /// so an inferred lambda beside a typed function takes its types. <see langword="false"/>
    /// when they conflict.
    /// </summary>
    private static bool TryCombineShapes(
            FunctionTypeDescriptor? running, FunctionTypeDescriptor? next, out FunctionTypeDescriptor? combined) {
        if (running is null || next is null) {
            combined = running ?? next;
            return true;
        }
        combined = FunctionTypeDescriptor.Merge(running, next);
        return combined is not null;
    }

    /// <summary>
    /// Combines two published descriptors (D-463), after their constraints have combined. An
    /// absent side, an empty literal, takes the other; a side of unknown or error kind
    /// leaves the element unknown; otherwise the nested descriptors combine in turn and a
    /// function shape stays tracked only when both sides track it.
    /// </summary>
    private static ArrayTypeDescriptor? CombinePublished(ArrayTypeDescriptor? running, ArrayTypeDescriptor? next) {
        if (running is null) return next;
        if (next is null) return running;
        if (running.ElementKind is GrobType.Unknown or GrobType.Error || next.ElementKind is GrobType.Unknown or GrobType.Error) {
            return UnknownContents;
        }
        FunctionTypeDescriptor? shape =
            running.ElementFunctionDescriptor is { } left && next.ElementFunctionDescriptor is { } right
                ? FunctionTypeDescriptor.Merge(left, right)
                : null;
        return new ArrayTypeDescriptor(
            running.ElementKind, running.ElementNamedTypeName ?? next.ElementNamedTypeName,
            CombinePublished(running.ElementArrayDescriptor, next.ElementArrayDescriptor), shape);
    }

    /// <summary>
    /// The checking constraint an array element gives (D-463): a literal's kept constraint,
    /// through any grouping, or the published descriptor of anything else, which was checked
    /// where it was built. An empty literal gives none.
    /// </summary>
    private ArrayTypeDescriptor? ArrayConstraintOf(Expression element) => element switch {
        ArrayLiteralExpr literal => _arrayLiteralConstraints.GetValueOrDefault(literal),
        GroupingExpr grouping => ArrayConstraintOf(grouping.Inner),
        _ => ArrayDescriptorOf(element),
    };

    /// <summary>
    /// The published descriptor an array element contributes (D-463): a literal's own,
    /// through any grouping, where an empty literal gives none and so takes its siblings';
    /// anything else with every element it does not describe marked unknown by
    /// <see cref="WithUnknownContents"/>, as its contents are not known to be empty.
    /// </summary>
    private ArrayTypeDescriptor? PublishedContentsOf(Expression element) => element switch {
        ArrayLiteralExpr literal => _arrayLiteralDescriptors.GetValueOrDefault(literal),
        GroupingExpr grouping => PublishedContentsOf(grouping.Inner),
        _ => WithUnknownContents(ArrayDescriptorOf(element)),
    };

    /// <summary>
    /// <paramref name="descriptor"/> with an absent descriptor, at any depth, made
    /// <see cref="UnknownContents"/>, so an array whose contents are not described does not
    /// take a sibling's published descriptor as an empty literal does.
    /// </summary>
    private static ArrayTypeDescriptor WithUnknownContents(ArrayTypeDescriptor? descriptor) => descriptor switch {
        null => UnknownContents,
        { ElementKind: GrobType.Array or GrobType.NullableArray } => new ArrayTypeDescriptor(
            descriptor.ElementKind, descriptor.ElementNamedTypeName,
            WithUnknownContents(descriptor.ElementArrayDescriptor), descriptor.ElementFunctionDescriptor),
        _ => descriptor,
    };

    /// <summary>
    /// Enforces that a struct array-literal element beyond the first shares not just the
    /// running flat element kind (already unified by <see cref="UnifyArrayElementType"/>) but
    /// the running named struct. Emits E0001 on a mismatch and returns
    /// <see langword="false"/> for it, so <see cref="FoldArrayElement"/> makes the literal's
    /// element kind <see cref="GrobType.Error"/> and nothing that takes the literal reports
    /// the cause again (D-464). A function or nested array element's identity is combined by
    /// <see cref="CombineElementContents"/>.
    /// </summary>
    private bool CheckArrayElementIdentity(GrobType elementKind, string? runningNamedTypeName, Expression element) {
        if (elementKind is not (GrobType.Struct or GrobType.NullableStruct) || runningNamedTypeName is null) return true;
        string? elementName = GetStructTypeName(element);
        if (elementName is null || string.Equals(elementName, runningNamedTypeName, StringComparison.Ordinal)) return true;
        EmitError(ErrorCatalog.E0001,
            $"Array literal elements must share a type; found '{runningNamedTypeName}' and '{elementName}'.",
            element.Range);
        return false;
    }

    /// <summary>
    /// Unifies an array literal's running element type with the next element's type
    /// (D-351), emitting E0001 on a genuine mismatch. Duplicates
    /// <see cref="UnifyTernaryArms"/>'s int/float-widening shape deliberately rather than
    /// reusing it directly — an array-literal mismatch needs array-specific wording
    /// ("array literal elements", not "ternary arms"), and <see cref="UnifyTernaryArms"/>'s
    /// T/T? nullable-widening arm has no clean array-literal analogue worth forcing through
    /// a shared parameterised helper for two call sites.
    /// </summary>
    private GrobType UnifyArrayElementType(GrobType running, GrobType next, SourceRange range) {
        if (running == GrobType.Error || next == GrobType.Error) return GrobType.Error;
        if (running == GrobType.Unknown || next == GrobType.Unknown) return GrobType.Unknown;
        if (running == next) return running;

        if ((running == GrobType.Int && next == GrobType.Float) ||
            (running == GrobType.Float && next == GrobType.Int)) {
            return GrobType.Float;
        }

        EmitError(ErrorCatalog.E0001,
            $"Array literal elements must share a type; found '{TypeName(running)}' and '{TypeName(next)}'.",
            range);
        return GrobType.Error;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Resolves to <see cref="GrobType.Map"/> (D-376). The literal's value-type descriptor is
    /// resolved via the existing, unchanged <see cref="ResolveMapValueDescriptor"/> from
    /// <c>node.TypeArguments</c> — the same producer a <c>map&lt;K, V&gt;</c> parameter/field/
    /// <c>var</c> annotation already uses — and stored in <see cref="_mapLiteralDescriptors"/>
    /// (mirroring <see cref="_arrayLiteralDescriptors"/>) so <see cref="MapDescriptorOf"/>'s
    /// literal tier can recover it for indexer and <c>for...in</c> typing. A malformed
    /// <c>map&lt;X&gt;</c> literal (fewer than two type arguments) resolves no descriptor —
    /// permissive, matching the array-literal analogue's missing-descriptor convention: no
    /// per-entry value check runs, but nothing crashes.
    /// </remarks>
    public override GrobType VisitMapLiteral(MapLiteralExpr node) {
        MapTypeDescriptor? descriptor = ResolveMapValueDescriptor(node.TypeArguments);
        if (descriptor is not null) {
            _mapLiteralDescriptors[node] = descriptor;
        }

        // E<duplicate-key> — collect seen keys; report the second occurrence, mirroring
        // TypeChecker.Declarations.cs's E2208 duplicate-field-name pattern.
        HashSet<string> seenKeys = new(StringComparer.Ordinal);
        foreach (MapEntry entry in node.Entries) {
            if (!seenKeys.Add(entry.Key)) {
                EmitError(ErrorCatalog.E0016,
                    $"Duplicate key '{entry.Key}' in map literal.",
                    entry.Range);
            }

            // Every entry's value is visited regardless of duplicate-key status — its own
            // identifiers/types must resolve, and a later pass walking the fully-annotated
            // tree still needs it, exactly as an array literal's later elements are visited
            // even after an earlier element failed unification.
            GrobType valueType = Visit(entry.Value);
            CheckMapEntryValue(entry, valueType, descriptor);
        }

        return GrobType.Map;
    }

    /// <summary>
    /// Checks a single map-literal entry's value against the literal's value-type descriptor
    /// (D-376), delegating the assignability rules to <see cref="IsMapValueCompatible"/> —
    /// the same predicate <see cref="CheckMapValueArgument"/> calls, so a map literal and a
    /// <c>set(key, value)</c> call can never diverge in what they accept. Only the diagnostic
    /// wording differs: a map entry has no <see cref="MemberAccessExpr"/> receiver to phrase
    /// the message around, which is why this is a separate method rather than a call to
    /// <see cref="CheckArrayElementArgument"/>. A mismatch is E0004 (never a new code,
    /// matching D-376's decision to reuse the existing argument-type-mismatch code). No
    /// descriptor available (a malformed <c>map&lt;X&gt;</c> literal) stays permissive.
    /// </summary>
    private void CheckMapEntryValue(MapEntry entry, GrobType argType, MapTypeDescriptor? descriptor) {
        if (descriptor is null || IsMapValueCompatible(argType, entry.Value, descriptor)) {
            return;
        }
        string argDisplay = GetStructTypeName(entry.Value) ?? TypeName(argType);
        string valueDisplay = descriptor.ValueNamedTypeName ?? TypeName(descriptor.ValueKind);
        EmitError(ErrorCatalog.E0004,
            $"Value for key '{entry.Key}' has type '{argDisplay}', which is not assignable to the map's value type '{valueDisplay}'.",
            entry.Value.Range);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Validates the condition is <c>bool</c> (E0001), visits both arms, and
    /// unifies their types via <see cref="UnifyTernaryArms"/> (E0001 on mismatch).
    /// </remarks>
    public override GrobType VisitTernary(TernaryExpr node) {
        GrobType condType = Visit(node.Condition);
        if (condType != GrobType.Bool && condType != GrobType.Error) {
            EmitError(ErrorCatalog.E0001,
                $"Ternary condition must be 'bool'; found '{TypeName(condType)}'.",
                node.Condition.Range);
        }
        GrobType thenType = Visit(node.Then);
        GrobType elseType = Visit(node.Else);
        GrobType mergedType = UnifyTernaryArms(thenType, elseType, node.Range);
        return CheckMergeIdentity(mergedType, [node.Then, node.Else], "Ternary", node.Range);
    }

    /// <summary>
    /// Unifies the types of two ternary (or switch-expression) arms into a single
    /// result type.  Emits E0001 when the arms are incompatible.
    /// </summary>
    /// <remarks>
    /// Rules (int/float widening and T → T? promotion are the only implicit
    /// conversions; everything else is an error):
    /// <list type="bullet">
    ///   <item><description>Error or Unknown propagates silently (cascade suppression).</description></item>
    ///   <item><description>Identical types → that type.</description></item>
    ///   <item><description><c>int</c> + <c>float</c> (either order) → <c>float</c>.</description></item>
    ///   <item><description><c>T</c> + <c>T?</c> (either order) → <c>T?</c>.</description></item>
    ///   <item><description>All other combinations → E0001, returns <see cref="GrobType.Error"/>.</description></item>
    /// </list>
    /// This method is <c>internal</c> so Sprint 4E's switch-expression arm unification
    /// can reuse it without code duplication.
    /// </remarks>
    internal GrobType UnifyTernaryArms(GrobType thenType, GrobType elseType, SourceRange range) {
        if (thenType == GrobType.Error || elseType == GrobType.Error) return GrobType.Error;
        if (thenType == GrobType.Unknown || elseType == GrobType.Unknown) return GrobType.Unknown;
        if (thenType == elseType) return thenType;

        // int ↔ float implicit widening across arms.
        if ((thenType == GrobType.Int && elseType == GrobType.Float) ||
            (thenType == GrobType.Float && elseType == GrobType.Int))
            return GrobType.Float;

        // T + T? widening: one arm is nullable, the other is the non-nullable element type.
        if (GrobTypeHelpers.ToNullable(thenType) == elseType) return elseType;
        if (GrobTypeHelpers.ToNullable(elseType) == thenType) return thenType;

        EmitError(ErrorCatalog.E0001,
            $"Ternary arms must produce the same type; " +
            $"found '{TypeName(thenType)}' and '{TypeName(elseType)}'.",
            range);
        return GrobType.Error;
    }

    /// <summary>
    /// Guards a ternary's or switch expression's merged result against the same
    /// side-channel-identity unsoundness PR #189 (Finding 4) closed for <c>??</c> — see
    /// <see cref="MergeIdentityMismatch"/>. Only <see cref="GrobType.Map"/>/
    /// <see cref="GrobType.Array"/>/<see cref="GrobType.Function"/>/
    /// <see cref="GrobType.Struct"/>/<see cref="GrobType.AnonStruct"/> carry a side-channel
    /// descriptor a later consumer (indexing, a call, a field access) might resolve
    /// against the wrong branch, so every other merged type — a scalar, or one already
    /// <see cref="GrobType.Error"/>/<see cref="GrobType.Unknown"/> — passes through
    /// unchecked. <paramref name="mergedType"/> is deliberately the merged flat type, not
    /// an <c>Unknown</c>/<c>Error</c>-unwrapped element: a nullable-widened merge (<c>T ?
    /// + T</c>) never reaches the five checkable kinds here (its flat tag is the
    /// <c>Nullable…</c> variant, not the bare one), which is a deliberate, narrower scope
    /// than <c>??</c>'s own element-unwrapped check — D-404 covers the exact-match case
    /// this sprint; a nullable-widened ternary/switch merge is not newly guarded.
    /// </summary>
    private GrobType CheckMergeIdentity(
            GrobType mergedType, IReadOnlyList<Expression> branches, string kindLabel, SourceRange range) {
        if (mergedType is GrobType.Error or GrobType.Unknown) return mergedType;
        if (mergedType is not (GrobType.Map or GrobType.Array or GrobType.Function or GrobType.Struct or GrobType.AnonStruct)) {
            return mergedType;
        }
        if (MergeIdentityMismatch(branches, mergedType) is string mismatch) {
            return EmitErrorAndReturn(ErrorCatalog.E0002,
                $"{kindLabel} arms must produce the same type: {mismatch}.",
                range);
        }
        return mergedType;
    }

    // -----------------------------------------------------------------------
    // Switch expression (§3.1) — patterns (D-277), exhaustiveness, arm unification.
    // -----------------------------------------------------------------------

    /// <inheritdoc/>
    /// <remarks>
    /// Type-checks each arm pattern against the scrutinee (D-277), proves exhaustiveness
    /// (§3.1) — a non-exhaustive switch is <see cref="ErrorCatalog.E0505"/> — and unifies
    /// every arm result to one type via <see cref="UnifyTernaryArms"/> (E0001 on
    /// mismatch), the same mechanism the ternary uses (Increment A). The resolved type
    /// of the whole expression is the unified arm type.
    /// </remarks>
    public override GrobType VisitSwitchExpr(SwitchExprNode node) {
        GrobType subjectType = Visit(node.Subject);

        GrobType resultType = GrobType.Error;
        bool haveResult = false;
        foreach (SwitchArm arm in node.Arms) {
            CheckPattern(arm.Pattern, subjectType);
            GrobType armType = Visit(arm.Result);
            if (!haveResult) {
                resultType = armType;
                haveResult = true;
            } else {
                resultType = UnifyTernaryArms(resultType, armType, arm.Result.Range);
            }
        }

        // Cascade suppression: a subject that already failed to type-check, or an
        // arm the parser dropped during local recovery (D-406), would otherwise
        // produce a derived, misleading non-exhaustiveness diagnostic — the dropped
        // arm might itself have been the one carrying exhaustiveness (the '_'
        // catch-all, a required bool arm, or the nil arm on a nullable subject).
        if (subjectType != GrobType.Error && !node.HadRecoveredArm && !IsExhaustive(subjectType, node.Arms)) {
            EmitError(ErrorCatalog.E0505,
                "Switch expression is not exhaustive; add a '_' arm or cover every possible value.",
                node.Range);
        }

        if (!haveResult) return GrobType.Error;
        return CheckMergeIdentity(resultType, node.Arms.Select(a => a.Result).ToList(), "Switch", node.Range);
    }

    /// <summary>
    /// Type-checks one switch-expression pattern against the scrutinee type (§3.1).
    /// A value pattern must be assignable to the scrutinee (E0001), with <c>nil</c>
    /// legal only on a nullable scrutinee; a relational pattern requires an ordered
    /// scrutinee and an assignable operand (E0001); a catch-all needs no check.
    /// </summary>
    private void CheckPattern(SwitchPattern pattern, GrobType subjectType) {
        switch (pattern) {
            case ValuePattern vp:
                CheckValuePattern(vp, subjectType);
                break;
            case RelationalPattern rp:
                CheckRelationalPattern(rp, subjectType);
                break;
            case CatchAllPattern:
                break;
        }
    }

    private void CheckValuePattern(ValuePattern vp, GrobType subjectType) {
        GrobType patternType = Visit(vp.Value);
        if (patternType == GrobType.Error || subjectType == GrobType.Error) return;

        if (patternType == GrobType.Nil) {
            if (!GrobTypeHelpers.IsNullable(subjectType)) {
                EmitError(ErrorCatalog.E0001,
                    $"'nil' pattern is not valid for non-nullable scrutinee type '{TypeName(subjectType)}'.",
                    vp.Range);
            }
            return;
        }

        if (!IsPatternAssignable(patternType, subjectType)) {
            EmitError(ErrorCatalog.E0001,
                $"Switch pattern type '{TypeName(patternType)}' is not assignable to scrutinee type '{TypeName(subjectType)}'.",
                vp.Range);
        }
    }

    private void CheckRelationalPattern(RelationalPattern rp, GrobType subjectType) {
        GrobType operandType = Visit(rp.Operand);
        if (operandType == GrobType.Error || subjectType == GrobType.Error) return;

        if (!IsOrdered(subjectType)) {
            EmitError(ErrorCatalog.E0001,
                $"Relational pattern requires an ordered scrutinee ('int', 'float' or 'string'); found '{TypeName(subjectType)}'.",
                rp.Range);
            return;
        }

        if (!IsPatternAssignable(operandType, subjectType)) {
            EmitError(ErrorCatalog.E0001,
                $"Relational pattern operand type '{TypeName(operandType)}' is not assignable to scrutinee type '{TypeName(subjectType)}'.",
                rp.Range);
        }
    }

    private static bool IsOrdered(GrobType type) =>
        type == GrobType.Int || type == GrobType.Float || type == GrobType.String;

    /// <summary>
    /// A pattern type is assignable to the scrutinee when it equals the scrutinee's
    /// (nullable-unwrapped) type, or it is an <c>int</c> literal widening to a
    /// <c>float</c> scrutinee — the only implicit numeric conversion in Grob.
    /// </summary>
    private static bool IsPatternAssignable(GrobType patternType, GrobType subjectType) {
        GrobType target = GrobTypeHelpers.IsNullable(subjectType)
            ? GrobTypeHelpers.ElementType(subjectType)
            : subjectType;
        if (patternType == target) return true;
        return patternType == GrobType.Int && target == GrobType.Float;
    }

    /// <summary>
    /// Proves switch exhaustiveness (§3.1): a <c>_</c> arm, or a <c>bool</c> scrutinee
    /// with both <c>true</c> and <c>false</c> matched, or a nullable scrutinee with
    /// <c>nil</c> matched and the element type otherwise covered. Relational patterns
    /// never contribute.
    /// </summary>
    private static bool IsExhaustive(GrobType subjectType, IReadOnlyList<SwitchArm> arms) {
        if (arms.Any(arm => arm.Pattern is CatchAllPattern)) return true;

        if (subjectType == GrobType.Bool) {
            return HasBoolValueArm(arms, true) && HasBoolValueArm(arms, false);
        }

        if (GrobTypeHelpers.IsNullable(subjectType)) {
            if (!HasNilArm(arms)) return false;
            List<SwitchArm> nonNil = arms.Where(arm => !IsNilArm(arm)).ToList();
            return IsExhaustive(GrobTypeHelpers.ElementType(subjectType), nonNil);
        }

        return false;
    }

    private static bool HasBoolValueArm(IReadOnlyList<SwitchArm> arms, bool value) =>
        arms.Any(arm => arm.Pattern is ValuePattern { Value: BoolLiteralExpr b } && b.Value == value);

    private static bool IsNilArm(SwitchArm arm) =>
        arm.Pattern is ValuePattern { Value: NilLiteralExpr };

    private static bool HasNilArm(IReadOnlyList<SwitchArm> arms) =>
        arms.Any(IsNilArm);

    /// <inheritdoc/>
    /// <remarks>
    /// A numeric range only appears as a <c>for...in</c> subject. Validates that
    /// the bounds and any <c>step</c> are <c>int</c> (E0001) and that a literal
    /// descending range carries an explicit negative <c>step</c> (E0503).
    /// </remarks>
    public override GrobType VisitNumericRange(NumericRangeExpr node) {
        GrobType startType = Visit(node.Start);
        GrobType endType = Visit(node.End);
        GrobType stepType = node.Step is not null ? Visit(node.Step) : GrobType.Int;

        RequireIntRangeComponent(startType, node.Start.Range, "start bound");
        RequireIntRangeComponent(endType, node.End.Range, "end bound");
        if (node.Step is not null)
            RequireIntRangeComponent(stepType, node.Step.Range, "step");

        // A descending range needs an explicit negative step. Detectable only when
        // both bounds are integer literals; otherwise the direction is a runtime
        // property and is not rejected here.
        if (node.Step is null && IsLiteralDescending(node)) {
            EmitError(ErrorCatalog.E0503,
                "A descending numeric range requires an explicit negative 'step', as in '3..0 step -1'.",
                node.Range);
        }
        return GrobType.Unknown;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Sprint 5 Increment C — D-296 categories 1–3 only (top-level references).
    ///
    /// Registers each lambda parameter as <see cref="GrobType.Unknown"/> (inferred), or
    /// as the type a named-type method's function shape expects there (D-443,
    /// <see cref="_pendingLambdaShape"/>), with the <see cref="LambdaExpr"/> as its
    /// declaring node, satisfying the §3.1.1
    /// invariant: every identifier that resolves to a parameter carries a non-null
    /// <see cref="IdentifierExpr.Declaration"/>. The body is then visited in the
    /// parameter scope so all nested identifier nodes are resolved.
    ///
    /// The inferred body return type is stored in
    /// <see cref="_lambdaReturnTypes"/> keyed by this node, so
    /// <see cref="ValidateArrayMethodCall"/> can check predicate types (E0004 on
    /// <c>filter</c>). Category-4 upvalue capture is Increment D.
    /// </remarks>
    public override GrobType VisitLambda(LambdaExpr node) {
        // D-443: taken and cleared on entry, so only this lambda is typed by the context.
        SignatureType.FunctionShape? shape = _pendingLambdaShape;
        _pendingLambdaShape = null;

        // Open a scope for the lambda's parameters.
        _scopes.Push(new Dictionary<string, Symbol>());
        var lambdaParamTypes = new List<GrobType>(node.Parameters.Count);
        for (int i = 0; i < node.Parameters.Count; i++) {
            // A lambda's parameters are inferred, not declared: Unknown, unless a method
            // expects a function here, whose shape types them (D-443). Use the LambdaExpr
            // as the declaring node — Parameter is not an AstNode.
            Parameter p = node.Parameters[i];
            SignatureType.Concrete? expected = shape is not null && i < shape.Parameters.Count ? shape.Parameters[i] : null;
            GrobType paramType = expected?.Type ?? GrobType.Unknown;
            lambdaParamTypes.Add(paramType);
            RegisterSymbol(p.Name, paramType, p.Range.Start, node, typeIdentity: new SymbolTypeIdentity(
                NamedStructTypeName: expected?.NamedTypeName,
                ArrayDescriptor: expected is null ? null : NativeArrayDescriptor(expected)));
        }

        // Track a return-type context so VisitReturn can validate early-return stmts
        // inside a block-body lambda (E0005) and distinguish them from top-level
        // returns (E2203). Under a shape that returns a value, an explicit return is
        // checked against the shape's return type (D-443); otherwise it is permissive.
        _functionReturnTypes.Push(shape is not null && shape.ReturnType.Type != GrobType.Nil
            ? shape.ReturnType.Type
            : GrobType.Unknown);
        _controlFrameFloors.Push(_controlFrames.Count);

        // Infer the body type and store it for callers (e.g. ValidateArrayMethodCall).
        var returns = new List<LambdaReturn>();
        _lambdaReturns.Push(returns);
        GrobType bodyType = node.Body switch {
            LambdaExpressionBody exprBody => VisitStatementPositionExpression(exprBody.Expression),
            LambdaBlockBody blockBody => VisitLambdaBlock(blockBody),
            _ => GrobType.Unknown,
        };
        // A void call's result is Unknown at statement position; under a shape it is the
        // nil the call returns at run time, so a string shape rejects it (D-443).
        if (shape is not null && EndsInVoidCall(node.Body)) bodyType = GrobType.Nil;
        _lambdaReturnTypes[node] = bodyType;

        // Build and store the structural descriptor for this lambda (D-326); arity is exact.
        // Read while the parameters are still in scope, so a returned lambda or function
        // value resolves its own shape.
        (GrobType resultType, FunctionTypeDescriptor? resultDescriptor, List<LambdaReturn> results) =
            LambdaResult(node.Body, bodyType, returns);
        _lambdaDescriptors[node] = new FunctionTypeDescriptor(lambdaParamTypes, resultType, [], resultDescriptor) {
            ReturnIdentity = LambdaResultIdentity(node.Body, bodyType, returns),
        };
        _lambdaResults[node] = results;

        _lambdaReturns.Pop();
        _controlFrameFloors.Pop();
        _functionReturnTypes.Pop();
        _scopes.Pop();

        // Lambdas are now typed as GrobType.Function (D-326). Callers that need
        // the body return type use _lambdaReturnTypes; callers that need the structural
        // descriptor use _lambdaDescriptors.
        return GrobType.Function;
    }

    /// <summary>
    /// The result type and, when the result is a function, the function shape a lambda
    /// returns: its expression body's, or for a block body the combination of every
    /// <c>return</c> in it (<paramref name="returned"/>) and its final value (D-448
    /// Decision 7). A block that can end without a value contributes <c>nil</c>. A block
    /// whose last statement always leaves without being a <c>return</c>, an <c>if</c> and
    /// <c>else</c> that both return, has no final value of its own, so its result is the
    /// kind every <c>return</c> agrees on (<see cref="AgreedReturnKind"/>, D-463). The
    /// results themselves are returned too, each with the expression that gives it, so a
    /// site typed with a function type can take the lambda as that type
    /// (<see cref="TryAdoptLambda"/>, D-465).
    /// </summary>
    private (GrobType Type, FunctionTypeDescriptor? Descriptor, List<LambdaReturn> Results) LambdaResult(
            LambdaBody body, GrobType bodyType, List<LambdaReturn> returned) {
        if (body is LambdaExpressionBody exprBody) {
            FunctionTypeDescriptor? descriptor = ExpressionDescriptor(exprBody.Expression);
            return (bodyType, descriptor,
                [new LambdaReturn(bodyType, descriptor, ResultIdentity(exprBody.Expression, bodyType), exprBody.Expression)]);
        }
        var results = new List<LambdaReturn>(returned);
        switch (body) {
            case LambdaBlockBody { Block.Statements: [.., ExpressionStmt last] }:
                results.Add(new LambdaReturn(
                    bodyType, ExpressionDescriptor(last.Expression), ResultIdentity(last.Expression, bodyType), last.Expression));
                break;
            case LambdaBlockBody { Block.Statements: [.., AstNode last] } when AlwaysLeaves(last):
                if (last is not ReturnStmt) bodyType = AgreedReturnKind(returned) ?? bodyType;
                break;
            default:
                results.Add(new LambdaReturn(GrobType.Nil, null));
                break;
        }
        (GrobType type, FunctionTypeDescriptor? combined) = CombineFunctionResults(results) ?? (bodyType, null);
        return (type, combined, results);
    }

    /// <summary>
    /// The one kind every <c>return</c> of a block lambda gives, or <see langword="null"/>
    /// when they give more than one, an unknown or none. Where they differ the result stays
    /// the block's last value, which R-102 records.
    /// </summary>
    private static GrobType? AgreedReturnKind(List<LambdaReturn> returned) {
        if (returned.Count == 0) return null;
        GrobType kind = returned[0].Kind;
        return kind != GrobType.Unknown && returned.TrueForAll(r => r.Kind == kind) ? kind : null;
    }

    /// <summary>
    /// The identity of a value of kind <paramref name="kind"/> (D-463): the struct it
    /// constructs or names, or the element or value descriptor of the array or map it is, or
    /// <see langword="null"/> for none. Only the channel the kind has is read:
    /// <see cref="GetStructTypeName"/> gives an annotated binding its annotation's name
    /// whatever its kind, which is no struct identity for an <c>int</c> or an array.
    /// </summary>
    private PositionIdentity? ResultIdentity(Expression value, GrobType kind) => kind switch {
        GrobType.Struct or GrobType.NullableStruct or GrobType.AnonStruct or GrobType.NullableAnonStruct =>
            PositionIdentity.Of(GetStructTypeName(value), null, null),
        GrobType.Array or GrobType.NullableArray => PositionIdentity.Of(null, ArrayDescriptorOf(value), null),
        GrobType.Map or GrobType.NullableMap => PositionIdentity.Of(null, null, MapDescriptorOf(value)),
        _ => null,
    };

    /// <summary>
    /// The identity of a lambda's result (D-463), so the result is checked against a declared
    /// struct, array or map return as a value of it is: its expression body's, or for a
    /// block body the identity every <c>return</c> value in it and its final value agree on.
    /// A <c>nil</c> result adds nothing, as it fits any nullable return. Results that do
    /// not agree, or one with no identity, leave the result with none, which is permissive.
    /// </summary>
    private PositionIdentity? LambdaResultIdentity(LambdaBody body, GrobType bodyType, List<LambdaReturn> returned) {
        if (body is LambdaExpressionBody exprBody) return ResultIdentity(exprBody.Expression, bodyType);
        List<PositionIdentity?> identities = [.. returned.Where(r => r.Kind != GrobType.Nil).Select(r => r.Identity)];
        if (body is LambdaBlockBody { Block.Statements: [.., ExpressionStmt last] }) {
            identities.Add(ResultIdentity(last.Expression, bodyType));
        }
        return identities is [{ } first, ..] && identities.TrueForAll(first.Equals) ? first : null;
    }

    /// <summary>
    /// Whether control cannot run past <paramref name="statement"/>: a <c>return</c> or
    /// <c>throw</c>, a block whose last statement cannot, an <c>if</c> with an <c>else</c>
    /// where neither branch can, or a <c>try</c> whose body and every <c>catch</c> cannot
    /// (a <c>finally</c> cannot return, E2207, so it never decides). Any other statement may
    /// fall through, so a block lambda ending in one can end without a value.
    /// </summary>
    private static bool AlwaysLeaves(AstNode statement) => statement switch {
        ReturnStmt or ThrowStmt => true,
        BlockStmt { Statements: [.., Statement last] } => AlwaysLeaves(last),
        IfStmt { Else: { } elseBranch } ifStmt => AlwaysLeaves(ifStmt.Then) && AlwaysLeaves(elseBranch),
        TryStmt tryStmt => AlwaysLeaves(tryStmt.Body) && tryStmt.Catches.All(c => AlwaysLeaves(c.Body)),
        _ => false,
    };

    /// <summary>
    /// Combines a block lambda's results when each is a function value of tracked shape or
    /// <c>nil</c> and at least one is a function: the shapes merge
    /// (<see cref="FunctionTypeDescriptor.Merge"/>), and a <c>nil</c> or nullable result
    /// makes the result a nullable function. <see langword="null"/> when any result is
    /// another kind, an untracked function or a shape that conflicts, so the lambda carries
    /// no nested shape and matches no declared one.
    /// </summary>
    private static (GrobType Type, FunctionTypeDescriptor? Descriptor)? CombineFunctionResults(List<LambdaReturn> results) {
        FunctionTypeDescriptor? combined = null;
        bool nullable = false;
        foreach (LambdaReturn result in results) {
            if (result.Kind == GrobType.Nil) {
                nullable = true;
                continue;
            }
            if (result.Kind is not (GrobType.Function or GrobType.NullableFunction) || result.Descriptor is null) {
                return null;
            }
            nullable |= result.Kind == GrobType.NullableFunction;
            combined = combined is null ? result.Descriptor : FunctionTypeDescriptor.Merge(combined, result.Descriptor);
            if (combined is null) return null;
        }
        if (combined is null) return null;
        return (nullable ? GrobType.NullableFunction : GrobType.Function, combined);
    }

    /// <summary>
    /// Visits all statements in a block-body lambda and infers the return type.
    /// Returns the type of the last <see cref="ExpressionStmt"/>'s expression (the
    /// implicit last-expression result per D-276), the returned type when the last
    /// statement is a <c>return</c>, or <see cref="GrobType.Nil"/> otherwise.
    /// </summary>
    private GrobType VisitLambdaBlock(LambdaBlockBody blockBody) {
        IReadOnlyList<AstNode> stmts = blockBody.Block.Statements;
        if (stmts.Count == 0) return GrobType.Nil;

        for (int i = 0; i < stmts.Count - 1; i++)
            Visit(stmts[i]);

        // The last statement determines the implicit return type.
        AstNode last = stmts[stmts.Count - 1];
        if (last is ExpressionStmt exprStmt)
            return VisitStatementPositionExpression(exprStmt.Expression); // implicit return value; don't emit Pop
        Visit(last);
        // A final explicit return yields its value's type, not the nil of falling off the
        // end; a return already reported is Error, so it is not reported twice.
        return last is ReturnStmt ? _lastReturnType : GrobType.Nil;
    }

    /// <summary>True when the lambda's result is a void call, such as <c>print(...)</c>.</summary>
    private static bool EndsInVoidCall(LambdaBody body) => body switch {
        LambdaExpressionBody expression => IsVoidCall(expression.Expression),
        LambdaBlockBody { Block.Statements: [.., ExpressionStmt last] } => IsVoidCall(last.Expression),
        _ => false,
    };

    // -----------------------------------------------------------------------
    // Internal guards
    // -----------------------------------------------------------------------

    /// <summary>
    /// Unreachable: all <see cref="UnaryOperator"/> values are handled by the
    /// switch arms above. Throws an <see cref="InvalidOperationException"/> if
    /// a future sprint adds a new operator without updating <see cref="VisitUnary"/>.
    /// </summary>
    [ExcludeFromCodeCoverage(Justification = "Defensive guard: all UnaryOperator values are enumerated in the VisitUnary switch.")]
    private static GrobType ThrowUnknownUnaryOperator(UnaryExpr node) =>
        throw new InvalidOperationException(
            $"Unhandled unary operator '{node.Operator}' in TypeChecker.VisitUnary.");
}
