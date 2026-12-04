using Grob.Compiler.Ast;
using Grob.Core;
using Grob.Runtime;

namespace Grob.Compiler;

public sealed partial class TypeChecker {
    // -----------------------------------------------------------------------
    // Statements — visit children; return Unknown (statements have no type).
    // -----------------------------------------------------------------------

    /// <inheritdoc/>
    public override GrobType VisitBlock(BlockStmt node) {
        _scopes.Push(new Dictionary<string, Symbol>());
        foreach (Statement stmt in node.Statements) Visit(stmt);
        _scopes.Pop();
        return GrobType.Unknown;
    }

    /// <inheritdoc/>
    public override GrobType VisitVarDecl(VarDeclStmt node) {
        // A reserved identifier (formatAs, select) may not be bound (E1103, D-320).
        CheckReservedBindingName(node.Name, node.Range);

        // Check for same-scope re-declaration (E1102) before visiting the initializer
        // so we don't clobber a valid symbol if the name is already in this scope.
        // A pass-1 forward-reference placeholder (D-321, D-324) is not a redeclaration —
        // pass 2 finalises it here — so only a non-provisional entry counts as a duplicate.
        // Skipped entirely for a reserved identifier (Sprint 8 Increment E: 'formatAs' is
        // both reserved and a pre-registered NamespaceDecl symbol, D-342) — the E1103
        // above already fully explains the error; a name collision with the namespace
        // sentinel it also happens to overwrite is not a second, independent mistake.
        if (!_reservedIdentifiers.Contains(node.Name) &&
                _scopes.Peek().TryGetValue(node.Name, out Symbol? existing) && !existing.Provisional) {
            // Only suggest '=' when the prior binding is a mutable variable (a ':='
            // declaration). const, readonly, fn and type bindings cannot be reassigned,
            // so the hint would be false advice for a cross-kind collision (PR #92 review).
            string hint = existing.DeclarationNode is VarDeclStmt ? " Use '=' to reassign." : "";
            EmitError(ErrorCatalog.E1102,
                $"'{node.Name}' is already declared in this scope "
              + $"(first declared at line {existing.DeclaredAt.Line}).{hint}",
                node.Range);
            // Still visit the initializer for cascade suppression on its sub-expressions.
            Visit(node.Initializer);
            return GrobType.Unknown;
        }

        GrobType initType = Visit(node.Initializer);
        FunctionTypeDescriptor? initDesc = InitialiserDescriptor(node.Initializer);
        (GrobType symbolType, FunctionTypeDescriptor? symbolDesc, ArrayTypeDescriptor? symbolArrayDesc, MapTypeDescriptor? symbolMapDesc) =
            ResolveBindingFull(node.AnnotatedType, initType, initDesc, node.Initializer.Range, node.Initializer);
        RegisterSymbol(node.Name, symbolType, node.Range.Start, node,
            typeIdentity: new(symbolDesc, ArrayDescriptor: symbolArrayDesc, MapDescriptor: symbolMapDesc));
        return GrobType.Unknown;
    }

    /// <inheritdoc/>
    public override GrobType VisitExpressionStmt(ExpressionStmt node) {
        VisitStatementPositionExpression(node.Expression);
        return GrobType.Unknown;
    }

    /// <inheritdoc/>
    public override GrobType VisitReturn(ReturnStmt node) {
        // _lastReturnType is set after the value is visited, since a lambda inside the
        // value has returns of its own; a reported return leaves Error (cascade suppression).
        // A return outside any function body is a script-level return (E2203).
        // §22: use exit(<n>) to terminate a script. Still visit the value so its
        // sub-expressions are resolved (§3.1.1) and any nested errors surface.
        if (_functionReturnTypes.Count == 0) {
            EmitError(ErrorCatalog.E2203,
                "'return' is not valid at script level. Use 'exit(<n>)' to terminate a script with a status code.",
                node.Range);
            if (node.Value is not null) Visit(node.Value);
            _lastReturnType = GrobType.Error;
            return GrobType.Unknown;
        }

        if (IsInsideOwnFunctionsFinally()) {
            EmitError(ErrorCatalog.E2207, "'return' is not permitted inside a 'finally' block.", node.Range);
            if (node.Value is not null) Visit(node.Value);
            _lastReturnType = GrobType.Error;
            return GrobType.Unknown;
        }

        GrobType expected = _functionReturnTypes.Peek();

        // A bare 'return' yields nil. Since 'void' is not a user-declarable return
        // type (only print() is void — §"print() and void"), a bare return must
        // still satisfy the declared type: it is accepted only by a nullable or nil
        // return type, and is E0005 against a non-nullable one.
        GrobType actual = node.Value is not null ? Visit(node.Value) : GrobType.Nil;
        // A value already in error is not recorded, so its lambda is not rejected again.
        if (actual != GrobType.Error && _lambdaReturns.TryPeek(out List<LambdaReturn>? lambdaReturns)) {
            lambdaReturns.Add(node.Value is not null
                ? new LambdaReturn(actual, ExpressionDescriptor(node.Value), ResultIdentity(node.Value, actual))
                : new LambdaReturn(actual, null));
        }

        // An Unknown declared return type (a deferred type) is permissive; cascade
        // suppression covers an already-errored value.
        if (expected != GrobType.Unknown && actual != GrobType.Error
            && !ComputeReturnCompatibility(actual, expected, node.Value)) {
            EmitReturnTypeMismatch(node, actual, expected);
            _lastReturnType = GrobType.Error;
            return GrobType.Unknown;
        }
        _lastReturnType = actual;
        return GrobType.Unknown;
    }

    /// <summary>Emits E0005 for a return value or bare return incompatible with the
    /// enclosing function's declared return type.</summary>
    private void EmitReturnTypeMismatch(ReturnStmt node, GrobType actual, GrobType expected) {
        EmitError(ErrorCatalog.E0005,
            node.Value is not null
                ? $"Cannot return a value of type '{TypeName(actual)}' from a function declared to return '{TypeName(expected)}'."
                : $"A bare 'return' yields 'nil', which is not assignable to the declared return type '{TypeName(expected)}'.",
            node.Value is not null ? node.Value.Range : node.Range);
    }

    /// <summary>
    /// True when the current <c>return</c> site has a <see cref="ControlFrame.Finally"/>
    /// frame pushed since the enclosing function/lambda body began (Sprint 7
    /// Increment C, D-275/E2207). Bounded by <see cref="_controlFrameFloors"/> so a
    /// <c>finally</c> belonging to an <em>outer</em> function does not leak in — the
    /// D-276 carve-out for a nested block-body lambda.
    /// </summary>
    private bool IsInsideOwnFunctionsFinally() {
        int floor = _controlFrameFloors.Count > 0 ? _controlFrameFloors.Peek() : 0;
        return _controlFrames.Count > floor
            && _controlFrames.Take(_controlFrames.Count - floor).Contains(ControlFrame.Finally);
    }

    /// <summary>
    /// Returns <c>true</c> when <paramref name="actual"/> is assignable to
    /// <paramref name="expected"/> in the context of a return statement.
    /// For function-typed returns the structural descriptor is compared (D-326 Fix K).
    /// </summary>
    private bool ComputeReturnCompatibility(
        GrobType actual, GrobType expected, Expression? valueNode) {
        bool isFunctionReturn = expected == GrobType.Function || expected == GrobType.NullableFunction;
        bool actualIsFunction = actual == GrobType.Function || actual == GrobType.NullableFunction;
        if (isFunctionReturn && actualIsFunction && valueNode is not null) {
            // Structural descriptor comparison for any function-typed return value —
            // a direct lambda, a call result, or a bound function variable (D-326; Fix K).
            FunctionTypeDescriptor? expectedDesc =
                _functionReturnDescriptors.TryPeek(out FunctionTypeDescriptor? peeked) ? peeked : null;
            FunctionTypeDescriptor? actualDesc = ExpressionDescriptor(valueNode);
            return TypesAreAssignable(actual, expected, actualDesc, expectedDesc);
        }
        bool compatible = TypesAreAssignable(actual, expected);
        if (compatible && valueNode is not null) {
            compatible = IsReturnValueIdentityCompatible(expected, valueNode);
        }
        return compatible;
    }

    /// <summary>
    /// Checks a compatible-by-flat-kind return value against the declared return type's
    /// element/nominal identity — array element type (D-351) or map value type (D-464),
    /// then struct nominal identity. Split from <see cref="ComputeReturnCompatibility"/> to keep that method's
    /// cognitive complexity under the analyser bar.
    /// </summary>
    private bool IsReturnValueIdentityCompatible(GrobType expected, Expression valueNode) {
        // Array element type (D-351) and map value type (D-464): the flat GrobType.Array or
        // GrobType.Map tag alone does not distinguish int[] from string[] or map<string, int>
        // from map<string, string>, so a returned collection whose element or value type
        // disagrees with the declared return's must still be rejected.
        ArrayTypeDescriptor? expectedArrayDescriptor =
            _functionReturnArrayDescriptors.TryPeek(out ArrayTypeDescriptor? peekedArray) ? peekedArray : null;
        MapTypeDescriptor? expectedMapDescriptor =
            _functionReturnMapDescriptors.TryPeek(out MapTypeDescriptor? peekedMap) ? peekedMap : null;
        if (!CollectionIdentityAssignable(expected, expectedArrayDescriptor, expectedMapDescriptor, valueNode)) return false;
        // Struct nominal identity (fix/compiler-struct-nominal-identity, Site C): the flat
        // GrobType.Struct tag alone does not distinguish the declared return type's struct
        // name from a differently-named struct actually returned.
        string? expectedNamedTypeName =
            _functionReturnStructNames.TryPeek(out string? name) ? name : null;
        return !IsStructNominalMismatch(expected, expectedNamedTypeName, valueNode);
    }

    /// <summary>
    /// Type-checks a <c>throw</c> statement's operand (Sprint 7 Increment A,
    /// D-274). The operand must resolve to <c>GrobError</c> or one of its ten
    /// leaves (D-284); anything else is E0014. Reuses the existing struct-type-name
    /// machinery (<see cref="GetFieldValueStructTypeName"/>) that field-value
    /// struct identity already relies on — no new resolution path.
    /// </summary>
    public override GrobType VisitThrow(ThrowStmt node) {
        GrobType operandType = Visit(node.Value);
        if (operandType == GrobType.Error) return GrobType.Unknown; // cascade suppression

        string? typeName = GetFieldValueStructTypeName(node.Value);
        if (typeName is null || !ExceptionHierarchy.IsSubtypeOf(typeName, ExceptionHierarchy.Root)) {
            EmitError(ErrorCatalog.E0014,
                $"'throw' operand must be a '{ExceptionHierarchy.Root}' or a subtype; " +
                $"found '{typeName ?? TypeName(operandType)}'.",
                node.Value.Range);
        }
        return GrobType.Unknown;
    }

    /// <inheritdoc/>
    public override GrobType VisitAssignment(AssignmentStmt node) {
        if (node.Target is MemberAccessExpr memberTarget) {
            if (memberTarget.IsOptional) {
                EmitError(ErrorCatalog.E0206,
                    "Optional chaining '?.' cannot appear in an assignment target. Use '.' for field assignment.",
                    memberTarget.Range);
                return GrobType.Unknown;
            }
            GrobType fieldType = Visit(memberTarget);
            ReportReadonlyMemberTarget(memberTarget, memberTarget.Range,
                "Cannot assign to field of `readonly` binding.");
            GrobType rhsType = Visit(node.Value);
            if (fieldType is not (GrobType.Unknown or GrobType.Error) &&
                rhsType is not (GrobType.Unknown or GrobType.Error) &&
                !IsAssignableToField(memberTarget, fieldType, rhsType, node.Value)) {
                _diagnostics.Add(Diagnostic.Of(PickAssignabilityError(rhsType, fieldType),
                    node.Value.Range,
                    $"Cannot assign '{TypeName(rhsType)}' to field of type '{TypeName(fieldType)}'."));
            }
            return GrobType.Unknown;
        }

        if (node.Target is IndexExpr indexTarget) return VisitIndexAssignmentTarget(node, indexTarget);

        if (node.Target is not IdentifierExpr target) {
            // Any other assignment-target shape (none exist in the current grammar).
            Visit(node.Target);
            Visit(node.Value);
            return GrobType.Unknown;
        }

        Symbol? symbol = TryResolveAndBindMutableTarget(target);
        if (symbol is null) {
            Visit(node.Value);
            return GrobType.Unknown;
        }

        GrobType valueType = Visit(node.Value);

        // Type-check: value must be assignable to the binding's declared type.
        // An Unknown target type (e.g. a not-yet-tracked array element binding) is
        // permissive — there is nothing concrete to check against.
        // An Unknown value type (e.g. a lambda parameter or a deferred inference) is
        // also permissive — it could be the right type at runtime; the VM validates.
        if (symbol.Type != GrobType.Error && symbol.Type != GrobType.Unknown &&
            valueType != GrobType.Error && valueType != GrobType.Unknown &&
            !IsAssignableToBinding(symbol, valueType, node.Value)) {
            EmitError(PickAssignabilityError(valueType, symbol.Type),
                $"Cannot assign value of type '{TypeName(valueType)}' to binding '{target.Name}' of type '{TypeName(symbol.Type)}'.",
                node.Value.Range);
            // A refused value is not held, so the binding keeps what it held.
            return GrobType.Unknown;
        }

        RecordAssignedFunctionProvenance(symbol, node.Value);
        return GrobType.Unknown;
    }

    /// <summary>
    /// A binding holding a lambda keeps that lambda's inferred return (D-461) only while it
    /// holds nothing else: a function with a declared return assigned to it ends the
    /// exception, so a later read of the binding is compared as the declared type the value
    /// has, as the same value assigned directly would be. The symbol's descriptor is
    /// replaced, not edited, as other bindings may share it. A value with no tracked shape
    /// changes nothing, as the direct assignment of such a value is not compared either, and
    /// neither does an assignment to a <c>const</c>, a <c>readonly</c> or a <c>for...in</c>
    /// variable, which is refused and leaves the binding holding what it held. The checker
    /// walks in source order and keeps no flow, so a read it has already passed is
    /// unaffected, which D-461 records.
    /// </summary>
    private void RecordAssignedFunctionProvenance(Symbol symbol, Expression value) {
        if (symbol.DeclarationNode is ConstDecl or ReadonlyDecl or ForInStmt) return;
        if (symbol.FunctionDescriptor is not { } held) return;
        if (InitialiserDescriptor(value) is not { } assigned) return;
        symbol.FunctionDescriptor = held.AfterAssigning(assigned);
    }

    /// <summary>
    /// The store twin of <see cref="RecordAssignedFunctionProvenance"/> (D-463): a function
    /// stored into an element of an array of functions, or a value of a map of functions,
    /// whether by an index assignment, <c>append</c>, <c>insert</c> or <c>set</c>, ends the
    /// inferred return of the shape the collection records as an assignment ends a binding's,
    /// by <see cref="FunctionTypeDescriptor.AfterAssigning"/>. <paramref name="collection"/> is
    /// the array or map the value goes into. The descriptor is replaced, never edited, and only
    /// on the binding the store goes through, so an alias taken before it keeps what it read
    /// (R-96). Callers make no call for a store refused for its value, its <c>insert</c>
    /// index or its <c>set</c> key, or made through an index that is itself an error; a
    /// <c>readonly</c> root, whose store
    /// E0204 refuses, a collection reached other than by index from a binding, a collection
    /// with no tracked function shape and a value with no tracked shape change nothing.
    /// </summary>
    private void RecordStoredFunctionProvenance(Expression collection, Expression value) {
        if (InitialiserDescriptor(value) is not { } stored) return;
        if (ArrayDescriptorOf(collection) is { ElementFunctionDescriptor: { } held } array) {
            ReplaceArrayDescriptor(collection, new ArrayTypeDescriptor(
                array.ElementKind, array.ElementNamedTypeName, array.ElementArrayDescriptor, held.AfterAssigning(stored)));
        } else if (MapDescriptorOf(collection) is { ValueFunctionDescriptor: { } heldValue } map) {
            ReplaceMapDescriptor(collection, new MapTypeDescriptor(
                map.ValueKind, map.ValueNamedTypeName, map.ValueArrayDescriptor, heldValue.AfterAssigning(stored)));
        }
    }

    /// <summary>
    /// Puts <paramref name="updated"/> where <see cref="ArrayDescriptorOf"/> reads
    /// <paramref name="collection"/>'s descriptor from: the binding's own, or the element or
    /// value descriptor of the array or map it indexes, rebuilt outwards to the binding.
    /// </summary>
    private void ReplaceArrayDescriptor(Expression collection, ArrayTypeDescriptor updated) {
        switch (collection) {
            case GroupingExpr grouping:
                ReplaceArrayDescriptor(grouping.Inner, updated);
                break;
            case IdentifierExpr id when StoreRootSymbol(id) is { } symbol:
                symbol.ArrayDescriptor = updated;
                break;
            case IndexExpr index when ArrayDescriptorOf(index.Target) is { } outer:
                ReplaceArrayDescriptor(index.Target, new ArrayTypeDescriptor(
                    outer.ElementKind, outer.ElementNamedTypeName, updated, outer.ElementFunctionDescriptor));
                break;
            case IndexExpr index when MapDescriptorOf(index.Target) is { } outerMap:
                ReplaceMapDescriptor(index.Target, new MapTypeDescriptor(
                    outerMap.ValueKind, outerMap.ValueNamedTypeName, updated, outerMap.ValueFunctionDescriptor));
                break;
        }
    }

    /// <summary>
    /// Puts <paramref name="updated"/> where <see cref="MapDescriptorOf"/> reads
    /// <paramref name="collection"/>'s descriptor from. A map is never an array's element, so
    /// only a binding, through any grouping, holds one.
    /// </summary>
    private void ReplaceMapDescriptor(Expression collection, MapTypeDescriptor updated) {
        switch (collection) {
            case GroupingExpr grouping:
                ReplaceMapDescriptor(grouping.Inner, updated);
                break;
            case IdentifierExpr id when StoreRootSymbol(id) is { } symbol:
                symbol.MapDescriptor = updated;
                break;
        }
    }

    /// <summary>
    /// The binding a store into a collection goes through, or <see langword="null"/> for a
    /// <c>readonly</c> one, whose store is refused (E0204) and changes nothing. A <c>const</c>
    /// holds no array or map (D-289), so it needs no arm.
    /// </summary>
    private Symbol? StoreRootSymbol(IdentifierExpr id) =>
        LookupSymbol(id.Name) is { DeclarationNode: not ReadonlyDecl } symbol ? symbol : null;

    /// <summary>
    /// Whether <paramref name="value"/> may be assigned to <paramref name="symbol"/>, a
    /// binding or a parameter: its kind and a function type's shape
    /// (<see cref="IsAssignableToFunctionShape"/>), then the array element type or map value
    /// type the symbol records, as its <c>:=</c> or annotation compared (D-464). A symbol
    /// whose element or value type is not known compares neither.
    /// </summary>
    private bool IsAssignableToBinding(Symbol symbol, GrobType valueType, Expression value) =>
        IsAssignableToFunctionShape(valueType, value, symbol.Type, symbol.FunctionDescriptor) &&
        CollectionIdentityAssignable(symbol.Type, symbol.ArrayDescriptor, symbol.MapDescriptor, value);

    /// <summary>
    /// Whether <paramref name="value"/> may be assigned to the struct field
    /// <paramref name="target"/> names, of kind <paramref name="fieldType"/>: its kind and a
    /// function field's shape, then the array element type or map value type the field's
    /// declaration records (D-464). Only a declared type's field is compared: an anonymous
    /// struct's fields are known from the first literal of their shape, which a later literal
    /// of the same shape and another element type shares, so they stay permissive.
    /// </summary>
    private bool IsAssignableToField(MemberAccessExpr target, GrobType fieldType, GrobType valueType, Expression value) {
        ResolvedFieldInfo? declared = GetStructTypeName(target.Target) is { } typeName
            ? _userTypeRegistry.TryGet(typeName)?.Fields.FirstOrDefault(f => f.Name == target.Member)
            : null;
        return IsAssignableToFunctionShape(valueType, value, fieldType, ExpressionDescriptor(target)) &&
            CollectionIdentityAssignable(fieldType, declared?.ArrayDescriptor, declared?.MapDescriptor, value);
    }

    /// <summary>
    /// Whether a value of <paramref name="valueType"/> may be assigned to a binding,
    /// parameter or struct field of <paramref name="targetType"/>. A target whose function
    /// type is known keeps it: the value's shape must match, as a declaration's initialiser
    /// must (D-326, D-448), since a later call through the target is checked against that
    /// type. A function value whose shape is not tracked, such as an anonymous struct's
    /// field, cannot be shown to match and is rejected. A target with no tracked shape
    /// compares the flat kind only.
    /// </summary>
    private bool IsAssignableToFunctionShape(
            GrobType valueType, Expression value, GrobType targetType, FunctionTypeDescriptor? targetDescriptor) =>
        targetDescriptor is not null
            ? TypesAreAssignable(valueType, targetType, InitialiserDescriptor(value), targetDescriptor)
            : TypesAreAssignable(valueType, targetType);

    /// <summary>
    /// Whether a value may be stored as an element of an array, or a value of a map, whose
    /// element kind is <paramref name="elementKind"/> and whose function shape, for a
    /// collection of functions, is <paramref name="elementShape"/> (D-463). Two tracked shapes
    /// are compared as two function types are; a value whose shape is not tracked, a native
    /// held as a value or an anonymous struct's field, compares the flat kind, as a
    /// collection with no element descriptor does (D-351) and as such a store did before.
    /// </summary>
    private bool IsAssignableToElementShape(
            GrobType valueType, Expression value, GrobType elementKind, FunctionTypeDescriptor? elementShape) =>
        elementShape is not null && InitialiserDescriptor(value) is { } valueShape
            ? TypesAreAssignable(valueType, elementKind, valueShape, elementShape)
            : TypesAreAssignable(valueType, elementKind);

    /// <inheritdoc/>
    /// <remarks>
    /// Sprint 9 Increment A4 (D-359): an <see cref="IndexExpr"/> target
    /// (<c>arr[i] += v</c>) is delegated to <see cref="VisitIndexCompoundAssignmentTarget"/>,
    /// mirroring <see cref="VisitIndexAssignmentTarget"/>'s shape. Sprint 9 Increment A4b
    /// (D-360): a <see cref="MemberAccessExpr"/> target (<c>obj.field += v</c>) is
    /// delegated to <see cref="VisitMemberCompoundAssignmentTarget"/> — the identifier-target
    /// path below is otherwise unchanged.
    /// </remarks>
    public override GrobType VisitCompoundAssignment(CompoundAssignmentStmt node) {
        if (node.Target is MemberAccessExpr memberTarget) {
            return VisitMemberCompoundAssignmentTarget(node, memberTarget);
        }

        if (node.Target is IndexExpr indexTarget) {
            return VisitIndexCompoundAssignmentTarget(node, indexTarget);
        }

        if (node.Target is not IdentifierExpr target) {
            Visit(node.Target);
            Visit(node.Value);
            return GrobType.Unknown;
        }

        Symbol? symbol = TryResolveAndBindMutableTarget(target);
        if (symbol is null) {
            Visit(node.Value);
            return GrobType.Unknown;
        }

        GrobType valueType = Visit(node.Value);
        EmitCompoundOperatorTypeCheck(symbol.Type, valueType, node.Operator, node.Range);
        return GrobType.Unknown;
    }

    /// <summary>
    /// Sprint 9 Increment A4 (D-359): array/map index compound-assignment target
    /// (<c>arr[i] += v</c>). Mirrors <see cref="VisitIndexAssignmentTarget"/>'s shape:
    /// visiting the target resolves the receiver's real element type (D-351) via the
    /// existing <c>VisitIndex</c> path (permissively <see cref="GrobType.Unknown"/> for a
    /// receiver whose element/value type could not be determined), <see
    /// cref="FindReadonlyRoot"/> raises <see cref="ErrorCatalog.E0204"/> exactly as the
    /// plain-assignment path does, and the operator/operand check reuses
    /// <see cref="EmitCompoundOperatorTypeCheck"/> — the identical rule the
    /// identifier-target path already applies. Sprint 9 Increment C0b-1: the RHS is checked
    /// against a known map element's unwrapped <c>V</c>, not its nullable <c>V?</c> — see
    /// <see cref="UnwrapMapElementTypeForMutation"/> for the shared carve-out rationale.
    /// </summary>
    private GrobType VisitIndexCompoundAssignmentTarget(CompoundAssignmentStmt node, IndexExpr indexTarget) {
        GrobType elementType = Visit(indexTarget);
        GrobType valueType = Visit(node.Value);
        if (FindReadonlyRoot(indexTarget) is not null) {
            EmitError(ErrorCatalog.E0204,
                "Cannot mutate element of `readonly` binding.",
                node.Range);
        }
        GrobType checkType = UnwrapMapElementTypeForMutation(elementType, indexTarget);
        if (checkType != GrobType.Unknown) {
            EmitCompoundOperatorTypeCheck(checkType, valueType, node.Operator, node.Range);
        }
        return GrobType.Unknown;
    }

    /// <summary>
    /// Sprint 9 Increment C0b-1: the D-359 map-element carve-out shared by
    /// <see cref="VisitIndexCompoundAssignmentTarget"/> and <see cref="VisitIndexIncrementTarget"/>
    /// — a map element types as <c>V?</c> (nullable) once its <see cref="MapTypeDescriptor"/>
    /// is known, but an in-place index mutation assumes present-or-faults-at-runtime
    /// (consistent with <c>GetIndex</c>'s existing nil-on-miss runtime permissiveness), so
    /// both callers check their operator/operand rule against the unwrapped <c>V</c>, not
    /// <c>V?</c>. Detected via <see cref="MapDescriptorOf"/> on the target (non-null only for
    /// a genuine map receiver with a known value type) rather than a bare nullable check, so a
    /// real <c>T?[]</c> array element — a different, already-nullable declared shape, not this
    /// carve-out's concern — is not silently unwrapped too.
    /// </summary>
    private GrobType UnwrapMapElementTypeForMutation(GrobType elementType, IndexExpr indexTarget) =>
        MapDescriptorOf(indexTarget.Target) is not null
            ? GrobTypeHelpers.ElementType(elementType)
            : elementType;

    /// <summary>
    /// Sprint 9 Increment A4b (D-360): struct field compound-assignment target
    /// (<c>obj.field += v</c>), closing the sibling gap D-359 named. Mirrors
    /// <see cref="VisitIndexCompoundAssignmentTarget"/>'s shape: visiting the target
    /// resolves the field's real type via the pre-existing <c>VisitMemberAccess</c> path
    /// (<see cref="MemberAccessExpr.ResolvedFieldType"/>, live since Sprint 6 Increment C —
    /// permissively <see cref="GrobType.Unknown"/> when the receiver's own type could not be
    /// resolved, the same honest gap the index-target map case carries), <see
    /// cref="FindReadonlyRoot"/> raises <see cref="ErrorCatalog.E0204"/> exactly as the
    /// plain-assignment path does, and the operator/operand check reuses <see
    /// cref="EmitCompoundOperatorTypeCheck"/> — the identical rule every other
    /// compound-assignment target path already applies.
    /// </summary>
    private GrobType VisitMemberCompoundAssignmentTarget(CompoundAssignmentStmt node, MemberAccessExpr memberTarget) {
        if (memberTarget.IsOptional) {
            EmitError(ErrorCatalog.E0206,
                "Optional chaining '?.' cannot appear in an assignment target. Use '.' for field assignment.",
                memberTarget.Range);
            return GrobType.Unknown;
        }
        GrobType fieldType = Visit(memberTarget);
        GrobType valueType = Visit(node.Value);
        ReportReadonlyMemberTarget(memberTarget, node.Range, "Cannot mutate field of `readonly` binding.");
        if (fieldType != GrobType.Unknown) {
            EmitCompoundOperatorTypeCheck(fieldType, valueType, node.Operator, node.Range);
        }
        return GrobType.Unknown;
    }

    /// <summary>
    /// The compound-assignment operator/operand validity rule shared by the
    /// identifier-target and index-target paths — arithmetic operators need matching
    /// int/float (with int-to-float widening either way), and <c>+=</c> also accepts
    /// <c>string</c>/<c>string</c> (concatenation). Skipped by callers when either side
    /// is already <see cref="GrobType.Error"/>.
    /// </summary>
    private void EmitCompoundOperatorTypeCheck(
            GrobType leftType, GrobType valueType, CompoundAssignmentOperator op, SourceRange range) {
        if (leftType == GrobType.Error || valueType == GrobType.Error) return;

        BinaryOperator binOp = CompoundOpToBinary(op);
        string opSym = OperatorSymbol(binOp);
        bool valid = (leftType == GrobType.Int && valueType == GrobType.Int) ||
                     (leftType == GrobType.Float && valueType == GrobType.Float) ||
                     (leftType == GrobType.Float && valueType == GrobType.Int) ||
                     (binOp == BinaryOperator.Add && leftType == GrobType.String && valueType == GrobType.String);
        if (!valid)
            EmitError(ErrorCatalog.E0002,
                $"Operator '{opSym}=' cannot be applied to types '{TypeName(leftType)}' and '{TypeName(valueType)}'.",
                range);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Sprint 9 Increment A4 (D-359): an <see cref="IndexExpr"/> target
    /// (<c>arr[i]++</c>/<c>--</c>) is delegated to <see cref="VisitIndexIncrementTarget"/>.
    /// Sprint 9 Increment A4b (D-360): a <see cref="MemberAccessExpr"/> target
    /// (<c>obj.field++</c>/<c>--</c>) is delegated to <see cref="VisitMemberIncrementTarget"/>.
    /// </remarks>
    public override GrobType VisitIncrement(IncrementStmt node) {
        if (node.Target is MemberAccessExpr memberTarget) {
            return VisitMemberIncrementTarget(node, memberTarget);
        }
        if (node.Target is IndexExpr indexTarget) {
            return VisitIndexIncrementTarget(node, indexTarget);
        }
        if (node.Target is not IdentifierExpr target) {
            Visit(node.Target);
            return GrobType.Unknown;
        }
        return VisitIdentifierIncrementTarget(node, target);
    }

    /// <summary>
    /// The pre-existing identifier-target increment/decrement rule — extracted verbatim
    /// from <see cref="VisitIncrement"/> so the new <see cref="IndexExpr"/> dispatch above
    /// does not push the dispatcher itself over the analyser's complexity bar.
    /// </summary>
    private GrobType VisitIdentifierIncrementTarget(IncrementStmt node, IdentifierExpr target) {
        Symbol? symbol = LookupSymbol(target.Name);
        if (symbol is null) {
            EmitError(ErrorCatalog.E1001,
                $"Undefined identifier '{target.Name}'.", target.Range);
            target.ResolvedType = GrobType.Error;
            target.Declaration = UnresolvedDecl.Instance;
            return GrobType.Unknown;
        }

        if (symbol.DeclarationNode is ConstDecl)
            EmitError(ErrorCatalog.E0201,
                $"Cannot apply '{(node.Kind == IncrementKind.Increment ? "++" : "--")}' to 'const' binding '{target.Name}'.",
                target.Range);
        else if (symbol.DeclarationNode is ReadonlyDecl)
            EmitError(ErrorCatalog.E0202,
                $"Cannot apply '{(node.Kind == IncrementKind.Increment ? "++" : "--")}' to 'readonly' binding '{target.Name}'.",
                target.Range);

        target.ResolvedType = symbol.Type;
        target.Declaration = symbol.DeclarationNode;

        if (symbol.Type == GrobType.Float) {
            EmitError(ErrorCatalog.E0002,
                $"Operator '{(node.Kind == IncrementKind.Increment ? "++" : "--")}' cannot be applied to type 'float'.",
                node.Range);
        } else if (symbol.Type != GrobType.Int && symbol.Type != GrobType.Error) {
            EmitError(ErrorCatalog.E0002,
                $"Operator '{(node.Kind == IncrementKind.Increment ? "++" : "--")}' cannot be applied to type '{TypeName(symbol.Type)}'.",
                node.Range);
        }

        return GrobType.Unknown;
    }

    /// <summary>
    /// Sprint 9 Increment A4 (D-359): array/map index increment/decrement target
    /// (<c>arr[i]++</c>/<c>--</c>). Mirrors the identifier-target int-only rule, except a
    /// receiver whose element/value type could not be determined stays permissive rather
    /// than being rejected — the same latitude <see cref="VisitIndexCompoundAssignmentTarget"/>
    /// gives compound assignment. Sprint 9 Increment C0b-1: a known map element unwraps its
    /// <c>V?</c> to <c>V</c> before this check via <see cref="UnwrapMapElementTypeForMutation"/>
    /// — the same carve-out <see cref="VisitIndexCompoundAssignmentTarget"/> applies — so
    /// <c>m[k]++</c> on a <c>map&lt;string, int&gt;</c> stays legal exactly as it compiled
    /// before this increment's nullable typing landed, while a genuinely unsupported value
    /// type (e.g. <c>map&lt;string, float&gt;</c>, which has no <c>++</c> operator) now
    /// correctly rejects where it was silently permissive before.
    /// </summary>
    private GrobType VisitIndexIncrementTarget(IncrementStmt node, IndexExpr indexTarget) {
        GrobType elementType = Visit(indexTarget);
        if (FindReadonlyRoot(indexTarget) is not null) {
            EmitError(ErrorCatalog.E0204,
                "Cannot mutate element of `readonly` binding.",
                node.Range);
        }

        GrobType checkType = UnwrapMapElementTypeForMutation(elementType, indexTarget);

        string opSym = node.Kind == IncrementKind.Increment ? "++" : "--";
        if (checkType == GrobType.Float) {
            EmitError(ErrorCatalog.E0002,
                $"Operator '{opSym}' cannot be applied to type 'float'.", node.Range);
        } else if (checkType != GrobType.Int && checkType != GrobType.Unknown && checkType != GrobType.Error) {
            EmitError(ErrorCatalog.E0002,
                $"Operator '{opSym}' cannot be applied to type '{TypeName(checkType)}'.", node.Range);
        }

        return GrobType.Unknown;
    }

    /// <summary>
    /// Sprint 9 Increment A4b (D-360): struct field increment/decrement target
    /// (<c>obj.field++</c>/<c>--</c>). Mirrors <see cref="VisitIndexIncrementTarget"/>'s
    /// int-only rule, including the same <see cref="GrobType.Unknown"/> latitude for a
    /// field whose type could not be resolved because the receiver's own type is unknown.
    /// </summary>
    private GrobType VisitMemberIncrementTarget(IncrementStmt node, MemberAccessExpr memberTarget) {
        if (memberTarget.IsOptional) {
            EmitError(ErrorCatalog.E0206,
                "Optional chaining '?.' cannot appear in an assignment target. Use '.' for field assignment.",
                memberTarget.Range);
            return GrobType.Unknown;
        }
        GrobType fieldType = Visit(memberTarget);
        ReportReadonlyMemberTarget(memberTarget, node.Range, "Cannot mutate field of `readonly` binding.");

        string opSym = node.Kind == IncrementKind.Increment ? "++" : "--";
        if (fieldType == GrobType.Float) {
            EmitError(ErrorCatalog.E0002,
                $"Operator '{opSym}' cannot be applied to type 'float'.", node.Range);
        } else if (fieldType != GrobType.Int && fieldType != GrobType.Unknown && fieldType != GrobType.Error) {
            EmitError(ErrorCatalog.E0002,
                $"Operator '{opSym}' cannot be applied to type '{TypeName(fieldType)}'.", node.Range);
        }

        return GrobType.Unknown;
    }

    // -----------------------------------------------------------------------
    // Private helpers
    // -----------------------------------------------------------------------

    /// <summary>
    /// Looks up <paramref name="target"/> as a mutable binding. On success emits any
    /// immutability diagnostics (E0201/E0202) and sets
    /// <see cref="IdentifierExpr.ResolvedType"/>/<see cref="IdentifierExpr.Declaration"/>.
    /// Returns <c>null</c> (with E1001 already emitted) when the symbol is undefined.
    /// </summary>
    private Symbol? TryResolveAndBindMutableTarget(IdentifierExpr target) {
        Symbol? symbol = LookupSymbol(target.Name);
        if (symbol is null) {
            EmitError(ErrorCatalog.E1001,
                $"Undefined identifier '{target.Name}'. Use ':=' to declare a new variable.",
                target.Range);
            target.ResolvedType = GrobType.Error;
            target.Declaration = UnresolvedDecl.Instance;
            return null;
        }

        if (symbol.DeclarationNode is ConstDecl)
            EmitError(ErrorCatalog.E0201,
                $"Cannot reassign 'const' binding '{target.Name}'.", target.Range);
        else if (symbol.DeclarationNode is ReadonlyDecl)
            EmitError(ErrorCatalog.E0202,
                $"Cannot reassign 'readonly' binding '{target.Name}'.", target.Range);
        else if (symbol.DeclarationNode is ForInStmt)
            EmitError(ErrorCatalog.E0504,
                $"Cannot reassign 'for...in' iteration variable '{target.Name}'; it is immutable within the loop body.",
                target.Range);

        target.ResolvedType = symbol.Type;
        target.Declaration = symbol.DeclarationNode;
        return symbol;
    }

    /// <summary>
    /// Sprint 9 Increment A2 (D-350) / A3 (D-351): array/map index-store target
    /// (<c>arr[i] = v</c>). Visiting the target cascades into the pre-existing
    /// <c>VisitIdentifier</c> path on the root identifier (or a nested <c>VisitIndex</c>
    /// read for a chained target like <c>matrix[r][c]</c>), setting
    /// <c>ResolvedType</c>/<c>Declaration</c> there exactly as the read side (D-348)
    /// already does, and now also resolving the receiver's real element type (D-351) —
    /// closing the A2 gap: <c>arr[0] = "x"</c> on an <c>int[]</c> is a mismatch. A receiver
    /// whose element/value type could not be determined resolves the target's element type
    /// as <see cref="GrobType.Unknown"/> and stays permissive, exactly as before. Sprint 9
    /// Increment C0b-1: a map with a known value type now types its target as <c>V?</c>, so
    /// <c>m[k] = v</c> validates too — <c>V</c> is assignable to <c>V?</c> under the ordinary
    /// nullable-widening rule (no special-case unwrap needed here, unlike the compound-
    /// assignment carve-out at <see cref="VisitIndexCompoundAssignmentTarget"/>: a plain
    /// store simply overwrites the slot, so there is no present-or-fault RHS to reconcile
    /// against a narrower type).
    /// </summary>
    private GrobType VisitIndexAssignmentTarget(AssignmentStmt node, IndexExpr indexTarget) {
        GrobType elementType = Visit(indexTarget);
        GrobType valueType = Visit(node.Value);
        if (FindReadonlyRoot(indexTarget) is not null) {
            EmitError(ErrorCatalog.E0204,
                "Cannot mutate element of `readonly` binding.",
                node.Range);
        }
        if (elementType != GrobType.Unknown && elementType != GrobType.Error && valueType != GrobType.Error &&
                !IsIndexRhsCompatible(elementType, indexTarget, node.Value, valueType)) {
            EmitError(ErrorCatalog.E0001,
                $"Cannot assign value of type '{TypeName(valueType)}' to array element of type '{TypeName(elementType)}'.",
                node.Value.Range);
            // A refused value is not stored, so the collection keeps what it held.
            return GrobType.Unknown;
        }
        // An index that is itself an error refuses the store too, with no second diagnostic.
        if (!_erroneousIndexes.Contains(indexTarget)) {
            RecordStoredFunctionProvenance(indexTarget.Target, node.Value);
        }
        return GrobType.Unknown;
    }

    /// <summary>
    /// Checks an index-write's right-hand side against the receiver's element type
    /// (D-351) — flat kind with a function element's shape (D-463), array element type (for
    /// a <c>T[][]</c> write), then struct nominal identity. Split from
    /// <see cref="VisitIndexAssignmentTarget"/> to keep that
    /// method's cognitive complexity under the analyser bar.
    /// </summary>
    private bool IsIndexRhsCompatible(GrobType elementType, IndexExpr indexTarget, Expression valueExpr, GrobType valueType) {
        ArrayTypeDescriptor? receiverElementDescriptor = ArrayDescriptorOf(indexTarget.Target);
        // Sprint 9 Increment C0b-1: for a map receiver the value's real shape lives on
        // Symbol.MapDescriptor, not ArrayDescriptor, so fall back to it exactly as the read
        // side (ArrayDescriptorOf's IndexExpr arm) already does — otherwise a nested-array or
        // struct map-value write (m["k"] = wrongArray / wrongStruct) is silently accepted
        // while the equivalent read is correctly rejected. Only one channel ever applies (an
        // array target is never a map target), so the fallback never masks an array descriptor.
        MapTypeDescriptor? receiverMapDescriptor = MapDescriptorOf(indexTarget.Target);
        // D-463: an element of an array of functions, or a value of a map of functions,
        // takes only a function of the shape the collection records; a collection or a value
        // with no tracked shape compares the flat kind.
        FunctionTypeDescriptor? expectedShape =
            receiverElementDescriptor?.ElementFunctionDescriptor ?? receiverMapDescriptor?.ValueFunctionDescriptor;
        bool compatible = IsAssignableToElementShape(valueType, valueExpr, elementType, expectedShape);
        if (compatible && elementType is GrobType.Array or GrobType.NullableArray) {
            ArrayTypeDescriptor? expectedArrayDescriptor =
                receiverElementDescriptor?.ElementArrayDescriptor ?? receiverMapDescriptor?.ValueArrayDescriptor;
            compatible = ArrayElementAssignable(ArrayDescriptorOf(valueExpr), expectedArrayDescriptor);
        }
        string? expectedNamedTypeName =
            receiverElementDescriptor?.ElementNamedTypeName ?? receiverMapDescriptor?.ValueNamedTypeName;
        if (compatible && IsStructNominalMismatch(elementType, expectedNamedTypeName, valueExpr)) {
            compatible = false;
        }
        return compatible;
    }

    private static BinaryOperator CompoundOpToBinary(CompoundAssignmentOperator op) => op switch {
        CompoundAssignmentOperator.PlusAssign => BinaryOperator.Add,
        CompoundAssignmentOperator.MinusAssign => BinaryOperator.Subtract,
        CompoundAssignmentOperator.StarAssign => BinaryOperator.Multiply,
        CompoundAssignmentOperator.SlashAssign => BinaryOperator.Divide,
        CompoundAssignmentOperator.PercentAssign => BinaryOperator.Modulo,
        _ => throw new GrobInternalException($"Unknown compound assignment operator: {op}"),
    };

    /// <summary>
    /// Walks the receiver chain of an assignment target — through any mix of
    /// <see cref="MemberAccessExpr"/> and <see cref="IndexExpr"/> nesting (Sprint 9
    /// Increment A2, D-350) — to find the root identifier. Returns the
    /// <see cref="ReadonlyDecl"/> if the root binding is readonly (D-291 deep
    /// immutability); otherwise returns <see langword="null"/>.
    /// </summary>
    private static ReadonlyDecl? FindReadonlyRoot(Expression target) {
        Expression current = target;
        while (true) {
            current = current switch {
                MemberAccessExpr ma => ma.Target,
                IndexExpr idx => idx.Target,
                _ => current,
            };
            if (current is not (MemberAccessExpr or IndexExpr)) break;
        }
        return current is IdentifierExpr { Declaration: ReadonlyDecl ro } ? ro : null;
    }

    /// <summary>
    /// The E0204 guard shared by the three member-target mutation forms (<c>=</c>,
    /// compound assignment and <c>++</c>/<c>--</c>). A <c>readonly</c> root is reported
    /// with <paramref name="readonlyMessage"/>. Otherwise, a property of a named type
    /// (D-356) is reported as read-only (D-440): the plugin computes it from the value's
    /// hidden fields, so there is no field for the VM's <c>SetProperty</c> to write.
    /// One root cause, one diagnostic: a <c>readonly</c> root suppresses the property
    /// report. Runs after the target is visited, so the receiver's type name is resolved.
    /// </summary>
    private void ReportReadonlyMemberTarget(MemberAccessExpr memberTarget, SourceRange range, string readonlyMessage) {
        if (FindReadonlyRoot(memberTarget) is not null) {
            EmitError(ErrorCatalog.E0204, readonlyMessage, range);
            return;
        }
        // An unknown member was already E1002 when the target was visited.
        string? typeName = GetStructTypeName(memberTarget.Target);
        if (typeName is not null && _catalogue.TryGetNamedType(typeName, out NamedTypeSurface? namedType) &&
            (namedType.Properties.ContainsKey(memberTarget.Member) || namedType.Methods.ContainsKey(memberTarget.Member))) {
            EmitError(ErrorCatalog.E0204,
                $"'{memberTarget.Member}' is a read-only property of '{typeName}'.", range);
        }
    }
}
