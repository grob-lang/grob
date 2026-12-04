using Grob.Compiler.Ast;
using Grob.Core;
using Grob.Runtime;

namespace Grob.Compiler;

/// <summary>
/// Three-pass type checker (D-166, D-323). Annotates the AST in place — sets
/// <see cref="IdentifierExpr.ResolvedType"/> and <see cref="IdentifierExpr.Declaration"/>
/// on every identifier node — and accumulates all type diagnostics into the
/// <see cref="DiagnosticBag"/> without stopping at the first error.
/// Emits no bytecode; that is Increment D.
/// </summary>
/// <remarks>
/// <para><b>Pass 1 — registration.</b> Walks every top-level <c>fn</c>, <c>type</c>
/// and value binding declaration and registers the name in the global scope with a
/// provisional <see cref="GrobType.Unknown"/> placeholder (D-166, D-321).</para>
/// <para><b>Pass 1.5 — value-binding type resolution.</b> Resolves the static type of
/// every top-level value binding (<c>readonly</c> / <c>var</c>) from its initialiser,
/// in initialiser-dependency order using a DFS. This means pass 2 sees the real type
/// when a function body reads a forward-declared value binding, rather than
/// <see cref="GrobType.Unknown"/> (D-323). Unannotated mutual cycles are detected
/// here and reported as E0303; annotated cycles surface at runtime as E5902.</para>
/// <para><b>Pass 2 — validation.</b> Walks all top-level items in source order,
/// resolving names, inferring types, checking arithmetic and comparison rules, and
/// reporting every violation via the diagnostic bag.</para>
/// <para><b>Cascade suppression.</b> When a sub-expression already produced an error,
/// its parent resolves to the compiler-internal <see cref="GrobType.Error"/> sentinel,
/// which is universally assignable. This ensures a single mistake does not cascade
/// into a storm of derived diagnostics.</para>
/// </remarks>
public sealed partial class TypeChecker : AstVisitor<GrobType> {
    private readonly DiagnosticBag _diagnostics;
    private readonly NamespaceSymbols _namespaces;

    /// <summary>
    /// The host's catalogue (D-426 Decision 2), read directly for named types: a lookup is
    /// one dictionary probe with nothing to cache, unlike the namespace symbols above.
    /// </summary>
    private readonly NativeCatalogue _catalogue;
    private readonly Stack<Dictionary<string, Symbol>> _scopes = new();

    // -----------------------------------------------------------------------
    // Control-frame stack (Sprint 4 Increments B and D; D-315).
    //
    // A frame is pushed on entering a loop (while / for...in) or a select, and
    // popped on exit. break / continue resolve against the stack, distinguishing
    // LOOP frames from SELECT frames:
    //   - break:    nearest frame is a SELECT  -> E2211 (break has no meaning in a
    //               select — D-301 removed fall-through, and it is not retargeted at
    //               an enclosing loop). A LOOP frame on top -> valid. Empty -> E2212.
    //   - continue: skip SELECT frames, target the nearest LOOP frame. None -> E2212.
    // select is therefore NOT loop-control-transparent (D-315).
    //
    // Sprint 7 Increment C adds a FINALLY frame, pushed around a try's finally
    // block when present. break/continue resolve it the same way as Select —
    // Peek()==Finally (break) or hitting Finally before any Loop while skipping
    // Select (continue) is E2207, "control flow inside finally" (D-275).
    // -----------------------------------------------------------------------
    private enum ControlFrame { Loop, Select, Finally }

    private readonly Stack<ControlFrame> _controlFrames = new();

    // -----------------------------------------------------------------------
    // Control-frame floor stack (Sprint 7 Increment C).
    //
    // Pushed in lockstep with _functionReturnTypes (VisitFnDecl, VisitLambda)
    // with the current _controlFrames.Count, so VisitReturn's E2207 check can
    // ask "is there a Finally frame pushed since MY function/lambda body
    // began" rather than seeing an enclosing function's frames. return exits
    // the enclosing function, not a loop, so — unlike break/continue, which
    // resolve via nearest-frame order and so are naturally shielded by any
    // construct nested inside the finally — it needs this floor to implement
    // the D-276 carve-out (return inside a nested block-body lambda inside a
    // finally exits only the lambda).
    // -----------------------------------------------------------------------
    private readonly Stack<int> _controlFrameFloors = new();

    // -----------------------------------------------------------------------
    // Function return-type stack (Sprint 5 Increment A).
    //
    // Pushed on entering a fn body and popped on exit, so VisitReturn can check a
    // returned value against the enclosing function's declared return type (E0005)
    // and reject a return that has no enclosing function (E2203). A non-empty stack
    // means "inside a function body".
    // -----------------------------------------------------------------------
    private readonly Stack<GrobType> _functionReturnTypes = new();

    // -----------------------------------------------------------------------
    // Lambda return-type inference (Sprint 5 Increment C).
    //
    // VisitLambda stores the inferred body return type here so that
    // ValidateArrayMethodCall can check 'filter' predicates against bool (E0004)
    // without exposing the inferred type as the lambda expression's GrobType.
    // -----------------------------------------------------------------------

    // LambdaExpr is a record whose GetHashCode recurses into nested AST nodes and
    // would stack-overflow on deeply nested lambdas. Use reference identity so the
    // dictionary entry is keyed by object identity, not structural equality.
    private readonly Dictionary<LambdaExpr, GrobType> _lambdaReturnTypes =
        new(ReferenceEqualityComparer.Instance);

    // -----------------------------------------------------------------------
    // Function-type structural descriptors (Sprint 5 Increment D — D-326).
    //
    // _functionReturnDescriptors is parallel to _functionReturnTypes: pushed and
    // popped in lockstep with it inside VisitFnDecl. Non-null when the enclosing
    // fn declares a function-type return annotation; null for primitive/collection
    // return types. Lambdas do NOT push to this stack (they push GrobType.Unknown
    // to _functionReturnTypes, so VisitReturn's expected-Unknown guard fires first).
    //
    // _lambdaDescriptors maps each lambda expression to its inferred structural
    // descriptor (arity + inferred body type), keyed by reference identity for the
    // same reason _lambdaReturnTypes is.
    // -----------------------------------------------------------------------
    private readonly Stack<FunctionTypeDescriptor?> _functionReturnDescriptors = new();

    // -----------------------------------------------------------------------
    // Function return-type struct name (fix/compiler-struct-nominal-identity,
    // Site C).
    //
    // Parallel to _functionReturnDescriptors: pushed and popped in lockstep with
    // it inside VisitFnDecl only — never for a lambda, which pushes GrobType.Unknown
    // to _functionReturnTypes so VisitReturn's expected != Unknown guard short-circuits
    // before this stack (or _functionReturnDescriptors) is ever consulted. Non-null
    // when the enclosing fn's declared return type is a named struct; null otherwise.
    // Read by ComputeReturnCompatibility so a returned value's own struct name can be
    // compared against the declared return type's name (IsStructNominalMismatch),
    // mirroring how a struct-typed parameter, field or binding annotation is checked.
    // -----------------------------------------------------------------------
    private readonly Stack<string?> _functionReturnStructNames = new();

    // Parallel to _functionReturnStructNames (D-351): non-null when the enclosing fn's
    // declared return type is T[] and the element type is known, so a returned array
    // value's own element type can be checked against the declared return element type
    // (ComputeReturnCompatibility) exactly as the struct name stack does for structs.
    private readonly Stack<ArrayTypeDescriptor?> _functionReturnArrayDescriptors = new();

    // The map twin of the stack above (D-464): non-null when the enclosing fn's declared
    // return type is map<string, V> with a known value type, so a returned map's value type
    // is checked against it and a call's result carries it (_callResultMapDescriptors).
    // Pushed and popped in lockstep with _functionReturnArrayDescriptors in VisitFnDecl.
    private readonly Stack<MapTypeDescriptor?> _functionReturnMapDescriptors = new();

    private readonly Dictionary<LambdaExpr, FunctionTypeDescriptor> _lambdaDescriptors =
        new(ReferenceEqualityComparer.Instance);

    // D-443: the function shape a named-type method expects at the argument being visited,
    // set only when that argument is a lambda. VisitLambda takes it on entry and clears it,
    // so a lambda nested in the body is never typed by its parent's context.
    private SignatureType.FunctionShape? _pendingLambdaShape;

    // The type the most recently checked 'return' yields: its value's type, nil for a bare
    // return, or Error once the return has been reported. A block lambda ending in a return
    // reads it as its result type.
    private GrobType _lastReturnType = GrobType.Unknown;

    // One entry per lambda being checked, innermost on top: the kind, function-type
    // descriptor and identity of each value its 'return' statements yield (a bare 'return'
    // is nil). A block lambda's result shape combines them with its final value
    // (LambdaResult, D-448 Decision 7; LambdaResultIdentity, D-463).
    private readonly Stack<List<LambdaReturn>> _lambdaReturns = new();

    /// <summary>
    /// One value a block lambda can return: its kind, for a function value whose shape is
    /// tracked that shape, and for a struct, array or map value its identity (D-463).
    /// <see cref="Value"/> is the expression that gives it, <see langword="null"/> for a bare
    /// <c>return</c> and a block that can end without a value.
    /// </summary>
    private readonly record struct LambdaReturn(
        GrobType Kind, FunctionTypeDescriptor? Descriptor, PositionIdentity? Identity = null, Expression? Value = null);

    // D-465: each lambda's results, its expression body or every value its block can return,
    // read while its parameters were in scope, so a site typed with a function type can take
    // the lambda as that type after the lambda's own scope has closed (TryAdoptLambda).
    private readonly Dictionary<LambdaExpr, List<LambdaReturn>> _lambdaResults =
        new(ReferenceEqualityComparer.Instance);

    // D-473: each const's folded value, for the constants that read it (FoldConstDecl). A const
    // whose fold faulted has no entry, so a reader of it does not fold.
    private readonly Dictionary<ConstDecl, GrobValue> _constFoldValues = new(ReferenceEqualityComparer.Instance);

    // D-381: print/exit have no runtime representation outside the dedicated Print/Exit
    // opcodes Compiler.Statements.cs emits for the exact bare-statement-call shape. These
    // two one-shot context flags let VisitCall/VisitIdentifier (TypeChecker.Expressions.cs)
    // distinguish that valid shape from every other use (wrong arity even in statement
    // position, or any use where a value is expected) without threading a parameter through
    // every Visit call. _isStatementPositionCall is set true only around the direct
    // top-level CallExpr of an ExpressionStmt; _isCallCalleePosition is set true only around
    // the synchronous Visit(node.Callee) call in VisitCall, so a bare (non-call) reference to
    // print/exit is still rejected in VisitIdentifier.
    private bool _isStatementPositionCall;
    private bool _isCallCalleePosition;

    // _callResultDescriptors maps a call expression to the structural descriptor of its
    // result, when the callee's declared return type is a function type (D-326; Fix I).
    // VisitVarDecl / VisitReadonlyDecl read it the same way they read _lambdaDescriptors
    // for a lambda initialiser, so `c: fn(): int := makeCounter()` checks structurally.
    // Keyed by reference identity, matching _lambdaDescriptors.
    private readonly Dictionary<CallExpr, FunctionTypeDescriptor> _callResultDescriptors =
        new(ReferenceEqualityComparer.Instance);

    // _callResultStructNames mirrors _callResultDescriptors for struct-typed return
    // values (Sprint 6 close): when a call's callee has a user-defined-type return
    // annotation, this records the declared type name so a `:=`-inferred binding from
    // that call (`box := makeBox()`) can resolve field access the same way a direct
    // struct-construction initialiser already does. Keyed by reference identity,
    // matching _callResultDescriptors.
    private readonly Dictionary<CallExpr, string> _callResultStructNames =
        new(ReferenceEqualityComparer.Instance);

    // _indexElementStructNames records the named type of an indexed array element or
    // map value (m := matches[0], byName["k"]) when VisitIndex checks the index, D-440. Reading it back later,
    // rather than re-resolving the array, keeps the binding's type when an inner scope
    // shadows the array's name. Keyed by reference identity, matching the call tables.
    private readonly Dictionary<IndexExpr, string> _indexElementStructNames =
        new(ReferenceEqualityComparer.Instance);

    // _callResultArrayDescriptors mirrors _callResultStructNames for T[]-returning calls
    // (D-351): when a call's callee has a T[] return annotation with a known element type,
    // this records the descriptor so a `:=`-inferred binding from that call
    // (`items := makeItems()`) carries the element type onward the same way a direct
    // array-literal initialiser does. Keyed by reference identity, matching
    // _callResultDescriptors.
    private readonly Dictionary<CallExpr, ArrayTypeDescriptor> _callResultArrayDescriptors =
        new(ReferenceEqualityComparer.Instance);

    // _callResultMapDescriptors is the map twin (D-464): a call whose callee returns
    // map<string, V>, a declared function or a function value, records the value descriptor
    // so a map argument, an assignment or an annotation given the call's result is compared
    // by its value type as a map literal or a map binding is. Keyed by reference identity,
    // matching the dictionaries above.
    private readonly Dictionary<CallExpr, MapTypeDescriptor> _callResultMapDescriptors =
        new(ReferenceEqualityComparer.Instance);

    // _arrayLiteralDescriptors maps each array-literal expression to its inferred element
    // descriptor (D-351), keyed by reference identity for the same reason
    // _lambdaDescriptors is. Populated by VisitArrayLiteral; consulted wherever an
    // array-typed binding or index expression needs to resolve its element type from a
    // literal initialiser.
    private readonly Dictionary<ArrayLiteralExpr, ArrayTypeDescriptor> _arrayLiteralDescriptors =
        new(ReferenceEqualityComparer.Instance);

    // _arrayLiteralConstraints maps each non-empty array literal to the descriptor its
    // elements were checked against (D-463), which keeps every function shape met where the
    // published descriptor in _arrayLiteralDescriptors leaves one untracked, so a literal
    // holding this one compares its siblings against those shapes. Populated by
    // VisitArrayLiteral; read only by ArrayConstraintOf.
    private readonly Dictionary<ArrayLiteralExpr, ArrayTypeDescriptor> _arrayLiteralConstraints =
        new(ReferenceEqualityComparer.Instance);

    // _mapLiteralDescriptors mirrors _arrayLiteralDescriptors for map<K, V>{ ... } literals
    // (D-376), keyed by reference identity for the same reason. Populated by VisitMapLiteral;
    // consulted wherever a map-typed binding, indexer or for...in loop needs to resolve its
    // value type from a literal initialiser rather than an identifier's carried descriptor.
    private readonly Dictionary<MapLiteralExpr, MapTypeDescriptor> _mapLiteralDescriptors =
        new(ReferenceEqualityComparer.Instance);

    // _memberAccessArrayDescriptors mirrors _callResultArrayDescriptors for a property
    // access that itself resolves to an array (D-377): map's 'keys'/'values' are the
    // first such case (K[]/V[]), composed from the receiver's MapTypeDescriptor in
    // ResolveMapPropertyAccess. Keyed by reference identity, matching the dictionaries
    // above, so a chained call on the result (m.keys.first(), m.values.contains(x))
    // resolves its element type rather than degrading to Unknown.
    private readonly Dictionary<MemberAccessExpr, ArrayTypeDescriptor> _memberAccessArrayDescriptors =
        new(ReferenceEqualityComparer.Instance);

    // _memberAccessFunctionDescriptors is the function-type twin of the dictionary above:
    // a read of a struct field declared with a function type (D-448), recorded by
    // ResolveStructFieldAccess, so the field is compared by shape on assignment and a
    // call through it checks its arguments and resolves its return type.
    private readonly Dictionary<MemberAccessExpr, FunctionTypeDescriptor> _memberAccessFunctionDescriptors =
        new(ReferenceEqualityComparer.Instance);

    // _builtInPropertyReceivers records, for a property read that resolved against a built-in
    // receiver (the properties of an array, a string and a map: length, isEmpty, keys,
    // values), the receiver's type as the checker's diagnostics spell it. The property is
    // computed by the VM, so an assignment to it has no field to write: ReportReadonlyMemberTarget
    // consults this to report E0204 (R-104, D-469), as it does for a named type's property
    // (D-440). Keyed by reference identity, matching the dictionaries above.
    private readonly Dictionary<MemberAccessExpr, string> _builtInPropertyReceivers =
        new(ReferenceEqualityComparer.Instance);

    // The spellings the E1002 messages already use for an array and a map receiver; the
    // element and value types are not carried to the diagnostic.
    private const string ArrayReceiverName = "T[]";
    private const string MapReceiverName = "map<string, V>";

    // -----------------------------------------------------------------------
    // Flow-sensitive narrowing (Sprint 5 Increment E; §6, §19.1 narrowing rule).
    //
    // Inside an `if (x != nil)` block, x is added here mapped to its non-nullable
    // element type. VisitIdentifier consults this map before falling back to the
    // symbol's declared type, so a reference to x resolves to T rather than T?
    // for the block's extent. The entry is removed on leaving the block, so x is
    // T? again outside it (and in the else-branch). Keyed by name; a nested
    // `if (x != nil)` does not re-add or remove an entry already present, so the
    // outer narrowing survives the inner block.
    // -----------------------------------------------------------------------
    private readonly Dictionary<string, GrobType> _narrowedTypes = new(StringComparer.Ordinal);

    // -----------------------------------------------------------------------
    // User-type registry (Sprint 6 Increment A).
    //
    // Populated during pass 2's visits to TypeDecl nodes (one entry per type).
    // Read by phase 2.5's cycle-detection DFS. Scoped to the compilation unit.
    // -----------------------------------------------------------------------
    private readonly UserTypeRegistry _userTypeRegistry = new();

    // Structural type registry (Sprint 6 Increment D).
    //
    // Holds synthesised UserTypeInfo entries keyed by the canonical structural
    // signature ("fieldA:GrobType1,fieldB:GrobType2" in sorted-name order).
    // Two #{ } literals with identical field names and value types share one entry.
    private readonly Dictionary<string, UserTypeInfo> _structuralTypes =
        new(StringComparer.Ordinal);

    // Returns type info from either the user-type or the structural registry.
    private UserTypeInfo? TryGetTypeInfo(string typeName) =>
        _userTypeRegistry.TryGet(typeName) ?? _structuralTypes.GetValueOrDefault(typeName);

    /// <summary>
    /// Initialises a new <see cref="TypeChecker"/> that writes into <paramref name="diagnostics"/>
    /// and resolves natives against <paramref name="catalogue"/> (D-426 Decision 2). The
    /// host builds the catalogue once and shares it; the checker never rebuilds it (D-338).
    /// </summary>
    public TypeChecker(DiagnosticBag diagnostics, NativeCatalogue catalogue) {
        ArgumentNullException.ThrowIfNull(diagnostics);
        ArgumentNullException.ThrowIfNull(catalogue);
        _diagnostics = diagnostics;
        _catalogue = catalogue;
        _namespaces = NamespaceSymbols.For(catalogue);
    }

    /// <summary>
    /// Runs the three-pass type check over <paramref name="unit"/>, mutating
    /// identifier nodes in-place and accumulating all diagnostics into the bag
    /// supplied at construction.
    /// </summary>
    public void Check(CompilationUnit unit) {
        ArgumentNullException.ThrowIfNull(unit);

        // Global scope lives for the whole compilation unit. Pre-sized for the
        // built-in functions (RegisterBuiltins, 3 names), the Sprint 7 GrobError
        // hierarchy (RegisterExceptionHierarchy) and the Sprint 8 namespace
        // registry (RegisterNamespaces) registered into it below — all three run
        // unconditionally on every compile, so without a capacity hint the
        // dictionary pays for repeated resize-and-copy growth on every single
        // compile regardless of source size (D-338).
        _scopes.Push(new Dictionary<string, Symbol>(
            3 + ExceptionHierarchy.AllNames.Count + _namespaces.Names.Length));

        // Seed the global scope with built-in functions (D-270). Must run
        // before Pass 1 so that user-defined names cannot shadow built-ins
        // at the top-level scope, and so that call sites do not get E1001.
        RegisterBuiltins();

        // Seed the global scope with the Sprint 7 GrobError hierarchy (D-284) as
        // built-in nominal types — not user 'type' declarations, so they carry no
        // pass-1/pass-2 registration of their own. Must also run before Pass 1,
        // for the same reason as RegisterBuiltins: so a colliding user 'type'
        // declaration (e.g. 'type IoError { ... }') is detected as a real E1102
        // redeclaration rather than silently shadowing the hierarchy leaf.
        RegisterExceptionHierarchy();

        // Seed the global scope with the Sprint 8 core-module namespaces (D-342) —
        // a third name category alongside value and type bindings. Must also run
        // before Pass 1, for the same shadowing reason as the two registrations
        // above.
        RegisterNamespaces();

        // Pass 1 — register top-level fn, type, and value-binding declarations with
        // provisional GrobType.Unknown placeholders (D-166, D-321, D-324). This lets any
        // top-level item reference any other top-level name without an E1001.
        // All declarations are registered as provisional so that pass 2 can detect
        // collisions uniformly at the finalising visit, always at the offending later decl.
        foreach (AstNode item in unit.TopLevel) {
            switch (item) {
                case FnDecl fn:
                    RegisterSymbol(fn.Name, GrobType.Unknown, fn.Range.Start, fn, provisional: true);
                    break;
                case TypeDecl td:
                    RegisterProvisionalTypeBinding(td.Name, td.Range.Start, td);
                    break;
                case ReadonlyDecl ro:
                    RegisterProvisionalValueBinding(ro.Name, ro.Range.Start, ro);
                    break;
                // D-424 Decision 6: a `param` name joins the top-level name space
                // here. Registration is not binding — supplying and validating a
                // parameter value is Sprint 10 (R-15). Phase 1.5 does not see
                // ParamDecl at all, so nothing about the declaration's type or its
                // default is resolved by this line.
                case ParamDecl pd:
                    RegisterProvisionalValueBinding(pd.Name, pd.Range.Start, pd);
                    break;
                case VarDeclStmt vd:
                    RegisterProvisionalValueBinding(vd.Name, vd.Range.Start, vd);
                    break;
            }
        }

        // Pass 1.5 — resolve the static type of each top-level value binding from
        // its initialiser, in dependency order, before pass 2 validates function
        // bodies. Without this pass a function body reading a forward-declared value
        // binding would see GrobType.Unknown and trigger a false E0005 (D-323).
        ResolveTopLevelValueBindingTypes(unit);

        // Pass 2 — validate all top-level items in source order, checking §19's
        // declaration order as we go (D-424 Decision 5). The ordering check rides
        // this walk rather than running as a pre-pass so its diagnostics
        // interleave with the rest in source order; see
        // TypeChecker.DeclarationOrder.cs for why that placement is load-bearing.
        _orderHighWater = DeclarationCategory.Import;
        _orderHighWaterItem = null;
        _paramIsMisordered = false;
        foreach (AstNode item in unit.TopLevel) {
            _paramIsMisordered = CheckDeclarationOrder(item);
            Visit(item);
        }
        _paramIsMisordered = false;

        // Phase 2.5 — §17.1 required-non-nullable field-cycle detection (D-287).
        // Must run after all TypeDecl pass-2 visits so every type's fields are resolved.
        DetectTypeCycles();

        _scopes.Pop();
    }

    // -----------------------------------------------------------------------
    // Fallback — return Unknown rather than throwing, so deferred node kinds
    // (Sprint 4+) are silently tolerated in Sprint 2 programs.
    // -----------------------------------------------------------------------

    /// <inheritdoc/>
    protected override GrobType DefaultVisit(AstNode node) => GrobType.Unknown;

    // -----------------------------------------------------------------------
    // Error nodes — required abstract overrides (§29.2 contract).
    // -----------------------------------------------------------------------

    /// <inheritdoc/>
    public override GrobType VisitErrorExpr(ErrorExpr node) => GrobType.Error;

    /// <inheritdoc/>
    public override GrobType VisitErrorStmt(ErrorStmt node) => GrobType.Unknown;

    /// <inheritdoc/>
    public override GrobType VisitErrorDecl(ErrorDecl node) => GrobType.Unknown;

    // -----------------------------------------------------------------------
    // Private helpers.
    // -----------------------------------------------------------------------

    /// <summary>
    /// Seeds the innermost scope with sentinel symbols for every Grob built-in
    /// function so that call sites resolve without emitting E1001.
    /// </summary>
    private void RegisterBuiltins() {
        RegisterBuiltinFn("print");
        RegisterBuiltinFn("exit");
        RegisterBuiltinFn("input");
    }

    /// <summary>
    /// Seeds the global scope and the user-type registry with the Sprint 7
    /// <c>GrobError</c> hierarchy (D-284) as built-in nominal types, registering the
    /// shared, pre-built sentinel <see cref="Symbol"/>, <see cref="TypeDecl"/> and
    /// <see cref="UserTypeInfo"/> <see cref="ExceptionHierarchy"/> caches per hierarchy
    /// member (all content-identical on every compile, so built once rather than
    /// re-synthesised per <see cref="Check"/> call — direct dictionary assignment here
    /// bypasses <see cref="RegisterSymbol"/>, whose job is building a fresh <c>Symbol</c>
    /// from per-call arguments that are constant in this case) so the existing Sprint 6B
    /// construction path
    /// (<see cref="ResolveConstructionTypeName"/>, <see cref="TypeCheckFieldValues"/>,
    /// <see cref="CollectSuppliedFields"/>, <see cref="EmitMissingFieldErrors"/>)
    /// resolves and constructs <c>throw IoError { ... }</c> completely unmodified
    /// (D-043). These are not user <c>type</c> declarations and carry no pass-1/
    /// pass-2 registration of their own.
    /// </summary>
    private void RegisterExceptionHierarchy() {
        foreach (string name in ExceptionHierarchy.AllNames) {
            _scopes.Peek()[name] = ExceptionHierarchy.SymbolFor(name);
            _userTypeRegistry.Register(ExceptionHierarchy.UserTypeInfoFor(name));
        }
    }

    /// <summary>
    /// Seeds the global scope with a <see cref="NamespaceDecl"/> sentinel symbol per
    /// namespace the catalogue or the hand table knows (D-342) — a name category
    /// that is neither a value nor a type binding. Mirrors
    /// <see cref="RegisterExceptionHierarchy"/>'s registration shape (including its D-338
    /// object-caching fix, via <see cref="NamespaceSymbols.SymbolFor"/>); unlike that
    /// registration, a namespace has no <see cref="UserTypeRegistry"/> entry, since it is
    /// never constructed as a struct value.
    /// </summary>
    private void RegisterNamespaces() {
        foreach (string name in _namespaces.Names) {
            _scopes.Peek()[name] = _namespaces.SymbolFor(name);
        }
    }

    private void RegisterBuiltinFn(string name) {
        BuiltinDecl decl = new(name);
        RegisterSymbol(name, GrobType.Unknown, SourceLocation.Unknown, decl);
    }

    /// <summary>
    /// Resolves a binding's final type and optional function descriptor from its
    /// annotation and the initializer's inferred type and descriptor. Emits E0104
    /// when a nullable value targets a non-nullable annotation, otherwise E0001 when
    /// annotation and initializer are incompatible.
    /// </summary>
    /// <param name="annotation">The optional syntactic type annotation on the binding.</param>
    /// <param name="initType">The resolved type of the initializer expression.</param>
    /// <param name="initDescriptor">
    /// The structural descriptor of the initializer, when it is a lambda expression
    /// (D-326). <see langword="null"/> for non-lambda initialisers.
    /// </param>
    /// <param name="initRange">The source range of the initializer, used for diagnostic placement.</param>
    /// <param name="initExpr">
    /// The initializer expression itself, when one exists and may hold a resolvable struct
    /// nominal identity (a struct/anon-struct construction, or an identifier/member access
    /// carrying one). <see langword="null"/> for a const binding, which cannot hold a
    /// struct-construction initialiser (<see cref="IsConstantExpr"/>). Used only to reject a
    /// struct-annotated binding whose initialiser is a differently-named struct — see
    /// <see cref="IsStructNominalMismatch"/>.
    /// </param>
    private (GrobType Type, FunctionTypeDescriptor? Descriptor, ArrayTypeDescriptor? ArrayDescriptor, MapTypeDescriptor? MapDescriptor) ResolveBindingFull(
        TypeRef? annotation, GrobType initType, FunctionTypeDescriptor? initDescriptor, SourceRange initRange,
        Expression? initExpr) {
        ArrayTypeDescriptor? initArrayDescriptor = initExpr is not null ? ArrayDescriptorOf(initExpr) : null;
        // Sprint 9 Increment C0b-1: mirrors initArrayDescriptor above — a ':='-inferred map
        // local (x := m, where m is a map<string, V>-typed identifier) carries its value
        // descriptor through binding the same way an inferred array local already does.
        MapTypeDescriptor? initMapDescriptor = initExpr is not null ? MapDescriptorOf(initExpr) : null;
        if (annotation is null) return (initType, initDescriptor, initArrayDescriptor, initMapDescriptor);

        // ResolveSignatureType (not ResolveTypeRefFull) so a user-defined struct annotation
        // resolves to a concrete struct kind and carries its declared name — otherwise every
        // struct-typed binding annotation resolves to Unknown and is never checked against
        // its initialiser at all, flatly or nominally (fix/compiler-struct-nominal-identity,
        // Site B; mirrors the parameter/field/native-argument sites, Sprint 6 close onward).
        (GrobType annotated, string? annotatedNamedTypeName, FunctionTypeDescriptor? annotatedDesc, ArrayTypeDescriptor? annotatedArrayDesc, MapTypeDescriptor? annotatedMapDesc) =
            ResolveSignatureType(annotation);
        if (annotated == GrobType.Unknown) return (initType, initDescriptor, initArrayDescriptor, initMapDescriptor); // unrecognised — permissive

        if (initType == GrobType.Error) return (GrobType.Error, null, null, null); // cascade suppression

        // A lambda or an array literal of lambdas written here takes the annotation's
        // function type when it fits it (D-465), so both are read again.
        if (initExpr is not null) {
            initDescriptor = DescriptorAtSite(initExpr, annotatedDesc);
            AdoptArrayLiteralTarget(initExpr, annotatedArrayDesc);
            initArrayDescriptor = ArrayDescriptorOf(initExpr);
        }

        bool compatible = IsBindingValueCompatible(
            (initType, initDescriptor, initArrayDescriptor, initMapDescriptor),
            (annotated, annotatedNamedTypeName, annotatedDesc, annotatedArrayDesc, annotatedMapDesc),
            initExpr);

        if (!compatible) {
            EmitError(PickAssignabilityError(initType, annotated),
                $"Cannot assign value of type '{TypeName(initType)}' to binding of type '{TypeName(annotated)}'.",
                initRange);
            return (GrobType.Error, null, null, null);
        }

        // Annotation wins (e.g. int → float widening is recorded as float).
        return (annotated, annotatedDesc, annotatedArrayDesc, annotatedMapDesc);
    }

    /// <summary>
    /// Reports whether a binding's initialiser is assignable to its resolved
    /// annotation — flat kind (with structural function-descriptor comparison, D-326),
    /// array element identity (D-351), map value identity (Sprint 9 Increment C0b-1),
    /// then struct nominal identity, in turn. Split from <see cref="ResolveBindingFull"/>
    /// to keep that method's cognitive complexity under the analyser bar, mirroring
    /// <see cref="IsFieldValueCompatible"/>/<see cref="IsParameterDefaultCompatible"/>'s
    /// identical extraction shape (<c>TypeChecker.Declarations.cs</c>). The two sides are
    /// bundled into the same tuple shapes <see cref="ResolveBindingFull"/> and
    /// <see cref="ResolveSignatureType"/> already produce — a review fix (SonarCloud
    /// S107) after the plain 10-parameter form exceeded the 7-parameter bar.
    /// </summary>
    private bool IsBindingValueCompatible(
            (GrobType Type, FunctionTypeDescriptor? Descriptor, ArrayTypeDescriptor? ArrayDescriptor, MapTypeDescriptor? MapDescriptor) init,
            (GrobType Kind, string? NamedTypeName, FunctionTypeDescriptor? FunctionDescriptor, ArrayTypeDescriptor? ArrayDescriptor, MapTypeDescriptor? MapDescriptor) annotated,
            Expression? initExpr) {
        bool isFunctionAnnotation = annotated.Kind == GrobType.Function || annotated.Kind == GrobType.NullableFunction;
        bool isArrayAnnotation = annotated.Kind == GrobType.Array || annotated.Kind == GrobType.NullableArray;
        bool isMapAnnotation = annotated.Kind == GrobType.Map || annotated.Kind == GrobType.NullableMap;
        bool compatible = isFunctionAnnotation
            ? TypesAreAssignable(init.Type, annotated.Kind, init.Descriptor, annotated.FunctionDescriptor)
            : TypesAreAssignable(init.Type, annotated.Kind);

        if (compatible && isArrayAnnotation && !ArrayElementAssignable(init.ArrayDescriptor, annotated.ArrayDescriptor)) {
            compatible = false;
        }

        // Sprint 9 Increment C0b-1: the flat Map tag matches on both sides, so the map's
        // value identity (V) is checked here the same way the array element gate above
        // checks T — otherwise map<string, int> would bind cleanly to a map<string, string>
        // annotation, silently defeating the value-type identity this increment introduced.
        if (compatible && isMapAnnotation && !MapValueAssignable(init.MapDescriptor, annotated.MapDescriptor)) {
            compatible = false;
        }

        if (compatible && initExpr is not null && IsStructNominalMismatch(annotated.Kind, annotated.NamedTypeName, initExpr)) {
            compatible = false;
        }

        return compatible;
    }

    /// <summary>
    /// Resolves a binding's final type from its optional annotation and its
    /// initializer's inferred type. Emits E0104 when a nullable value targets a
    /// non-nullable annotation, otherwise E0001 when annotation and initializer
    /// are incompatible. Used by <c>const</c>, which cannot hold a struct-construction
    /// initialiser (<see cref="IsConstantExpr"/>), so no initialiser expression is
    /// threaded through for the nominal-identity check.
    /// </summary>
    private GrobType ResolveBinding(TypeRef? annotation, GrobType initType, SourceRange initRange) =>
        ResolveBindingFull(annotation, initType, null, initRange, null).Type;

    /// <summary>
    /// Returns the structural function descriptor of a binding initialiser, when the
    /// initialiser is a lambda (from <see cref="_lambdaDescriptors"/>) or a call that
    /// returns a function type (from <see cref="_callResultDescriptors"/>); otherwise
    /// <see langword="null"/> (D-326; Fixes G and I). The initialiser must already have
    /// been visited so its descriptor is recorded.
    /// </summary>
    /// <summary>
    /// Returns the structural function descriptor of a binding initialiser. Delegates to
    /// <see cref="ExpressionDescriptor"/> so a lambda, a call returning a function type, or
    /// an identifier bound to a function-typed symbol all carry their descriptor through
    /// binding (D-326; Fixes G, I and the annotation-to-annotation case).
    /// </summary>
    private FunctionTypeDescriptor? InitialiserDescriptor(Expression initialiser) =>
        ExpressionDescriptor(initialiser);

    /// <summary>
    /// Returns the structural function descriptor of an arbitrary expression — a lambda,
    /// a call returning a function type, or an identifier bound to a function-typed symbol
    /// (D-326; Fix K). Used where a returned or assigned value may be a bound function
    /// variable rather than a direct lambda. The expression must already have been visited.
    /// </summary>
    private FunctionTypeDescriptor? ExpressionDescriptor(Expression expr) => expr switch {
        LambdaExpr lambda => _lambdaDescriptors.GetValueOrDefault(lambda),
        CallExpr call => _callResultDescriptors.GetValueOrDefault(call),
        IdentifierExpr id => LookupSymbol(id.Name)?.FunctionDescriptor,
        MemberAccessExpr member => _memberAccessFunctionDescriptors.GetValueOrDefault(member),
        GroupingExpr grp => ExpressionDescriptor(grp.Inner),
        // D-403: mirrors ArrayDescriptorOf's/MapDescriptorOf's identical NilCoalesce arm
        // exactly — a '??'-unwrapped nullable function value (f ?? g) must keep its
        // function descriptor, so a direct call on the grouped result ((f ?? g)()) still
        // resolves the declared return type instead of falling back to Unknown.
        BinaryExpr { Operator: BinaryOperator.NilCoalesce } binary =>
            CombinedDescriptor([binary.Left, binary.Right]),
        // D-404: the ternary/switch-expression twin of the NilCoalesce arm above — a
        // structural merge whose result is called directly, e.g. (cond ? f : g)(), must
        // keep a function descriptor too. VisitTernary/VisitSwitchExpr already guard
        // (MergeIdentityMismatch, D-404) that the branches' descriptors combine before
        // this arm is consulted; CombinedDescriptor returns that combination (D-448
        // Decision 7), so an inferred lambda arm takes a tracked arm's concrete types.
        TernaryExpr t => CombinedDescriptor([t.Then, t.Else]),
        SwitchExprNode sw => CombinedDescriptor([.. sw.Arms.Select(a => a.Result)]),
        // D-463: an element of an array of functions, or a value of a map of functions,
        // has the function type its collection's descriptor records, so fs[0] binds to that
        // type and a call through it is checked against it.
        IndexExpr index => ArrayDescriptorOf(index.Target)?.ElementFunctionDescriptor
            ?? MapDescriptorOf(index.Target)?.ValueFunctionDescriptor,
        _ => null,
    };

    /// <summary>
    /// The function shape of a value that may come from any of <paramref name="branches"/>:
    /// the combination of every branch's tracked shape (D-448 Decision 7), skipping a
    /// branch with none, as the D-403/D-404 arms did. Where two shapes conflict the merge
    /// check has already reported it, and the first shape stands.
    /// </summary>
    private FunctionTypeDescriptor? CombinedDescriptor(IReadOnlyList<Expression> branches) {
        FunctionTypeDescriptor? combined = null;
        foreach (Expression branch in branches) {
            if (ExpressionDescriptor(branch) is not { } descriptor) continue;
            combined = combined is null ? descriptor : FunctionTypeDescriptor.Merge(combined, descriptor) ?? combined;
        }
        return combined;
    }

    /// <summary>
    /// Returns the element-type descriptor of an arbitrary array-typed expression (D-351) —
    /// an array literal, a call returning <c>T[]</c>, an identifier bound to an array-typed
    /// symbol, or a chained index into a <c>T[][]</c> value. Mirrors
    /// <see cref="ExpressionDescriptor"/>'s shape for the function-descriptor channel. The
    /// expression must already have been visited so its descriptor is recorded.
    /// <para>
    /// The <c>IndexExpr</c> arm also falls back to <see cref="MapDescriptorOf"/>'s
    /// <c>ValueArrayDescriptor</c> (Sprint 9 Increment C0b-1) so <c>m["k"]</c> on a
    /// <c>map&lt;string, T[]&gt;</c> recovers its value's own element descriptor —
    /// composing the two descriptor systems at the one AST shape (<c>IndexExpr</c>) both
    /// can produce, the same way <c>ElementArrayDescriptor</c> composes a <c>T[][]</c>
    /// chain. Only one of the two ever applies to a given index target (an array cannot
    /// also be a map), so the fallback never masks a genuine array-chain descriptor.
    /// </para>
    /// </summary>
    private ArrayTypeDescriptor? ArrayDescriptorOf(Expression expr) => expr switch {
        ArrayLiteralExpr literal => _arrayLiteralDescriptors.GetValueOrDefault(literal),
        CallExpr call => _callResultArrayDescriptors.GetValueOrDefault(call),
        // Sprint 9 Increment C0b-2a (D-377): 'keys'/'values' are the first property
        // access whose own result is array-typed — resolved by ResolveMapPropertyAccess.
        MemberAccessExpr member => _memberAccessArrayDescriptors.GetValueOrDefault(member),
        IdentifierExpr id => LookupSymbol(id.Name)?.ArrayDescriptor,
        GroupingExpr grp => ArrayDescriptorOf(grp.Inner),
        // D-402: restores the symmetry D-401 deliberately left half-done — a '??'-unwrapped
        // nullable array (xs ?? []) must keep its element descriptor, mirroring
        // MapDescriptorOf's identical NilCoalesce arm exactly. Without this arm a '??'
        // result carried no element descriptor and typed Unknown, so indexing it
        // (`(xs ?? [])[0]`) fell back to Unknown instead of the real element type.
        BinaryExpr { Operator: BinaryOperator.NilCoalesce } binary =>
            ArrayDescriptorOf(binary.Left) ?? ArrayDescriptorOf(binary.Right),
        // D-404: the ternary/switch-expression twin of the NilCoalesce arm above — see
        // ExpressionDescriptor's identical arm for the full rationale (first-non-null in
        // source order; VisitTernary/VisitSwitchExpr's MergeIdentityMismatch guard already
        // proved every branch agrees before this arm runs).
        TernaryExpr t => ArrayDescriptorOf(t.Then) ?? ArrayDescriptorOf(t.Else),
        SwitchExprNode sw => sw.Arms.Select(a => ArrayDescriptorOf(a.Result)).FirstOrDefault(d => d is not null),
        IndexExpr index => ArrayDescriptorOf(index.Target)?.ElementArrayDescriptor
            ?? MapDescriptorOf(index.Target)?.ValueArrayDescriptor,
        _ => null,
    };

    /// <summary>
    /// Returns the value-type descriptor of an arbitrary map-typed expression — an
    /// identifier bound to a map-typed symbol, a map literal (D-376), or a parenthesised
    /// grouping of either. Mirrors <see cref="ArrayDescriptorOf"/>'s shape. A call to a declared
    /// function, or through a function value, that returns <c>map&lt;string, V&gt;</c> carries
    /// its value descriptor (D-464). A native call does not: there is still no map-returning
    /// native whose value identity a consumer needs (<c>env.all()</c> is a flat
    /// <c>map&lt;string, string&gt;</c>). The expression must already have been visited so its
    /// descriptor is recorded.
    /// </summary>
    private MapTypeDescriptor? MapDescriptorOf(Expression expr) => expr switch {
        IdentifierExpr id => LookupSymbol(id.Name)?.MapDescriptor,
        MapLiteralExpr literal => _mapLiteralDescriptors.GetValueOrDefault(literal),
        CallExpr call => _callResultMapDescriptors.GetValueOrDefault(call),
        GroupingExpr grp => MapDescriptorOf(grp.Inner),
        // D-401: a '??'-unwrapped nullable map (m ?? map<string,int>{}) must keep its
        // value descriptor — otherwise indexing the result silently regresses to
        // Unknown, undoing D-374's typing. Both operands describe the same map's value
        // shape by construction (TypesAreAssignable/MapValueAssignable already reject a
        // mismatched fallback), so either side's descriptor is authoritative; the left
        // is checked first since it is the nullable operand actually being unwrapped.
        BinaryExpr { Operator: BinaryOperator.NilCoalesce } binary =>
            MapDescriptorOf(binary.Left) ?? MapDescriptorOf(binary.Right),
        // D-404: the ternary/switch-expression twin of the NilCoalesce arm above — see
        // ArrayDescriptorOf's/ExpressionDescriptor's identical arms for the full rationale.
        TernaryExpr t => MapDescriptorOf(t.Then) ?? MapDescriptorOf(t.Else),
        SwitchExprNode sw => sw.Arms.Select(a => MapDescriptorOf(a.Result)).FirstOrDefault(d => d is not null),
        _ => null,
    };

    /// <summary>
    /// Derives a map value-lookup's result type — the nullable widening of the value
    /// kind, <see cref="GrobType.Unknown"/> when no descriptor is available — shared by
    /// <see cref="VisitIndex"/>'s <c>m[k]</c> typing and <c>get(key)</c>'s call-form
    /// typing (Sprint 9 Increment C0b-2a, D-377), so the two stay provably in agreement.
    /// </summary>
    private static GrobType MapValueResultType(MapTypeDescriptor? descriptor) =>
        GrobTypeHelpers.ToNullable(descriptor?.ValueKind ?? GrobType.Unknown);

    /// <summary>
    /// Maps a syntactic <see cref="TypeRef"/> to a <see cref="GrobType"/>,
    /// applying the nullable modifier when <see cref="TypeRef.IsNullable"/> is
    /// <c>true</c> (Sprint 3 Increment D — D-014).
    /// </summary>
    internal static GrobType ResolveTypeRef(TypeRef typeRef) {
        // Array type-ref (D-327): T[] resolves to Array; T[]? resolves to NullableArray.
        // The element type is not tracked at the GrobType level (deferred to generics sprint).
        if (typeRef is ArrayTypeRef arr)
            return arr.IsNullable ? GrobType.NullableArray : GrobType.Array;

        GrobType baseType = typeRef.Name switch {
            "int" => GrobType.Int,
            "float" => GrobType.Float,
            "string" => GrobType.String,
            "bool" => GrobType.Bool,
            "nil" => GrobType.Nil,
            // Unparameterised collection tags (Sprint 4 Increment C). Element/key/value
            // type tracking awaits generics (Sprint 5); the bare tag is enough for the
            // for...in lowering to select an iteration shape.
            "array" => GrobType.Array,
            "map" => GrobType.Map,
            _ => GrobType.Unknown, // void, user-defined types, generics — deferred Sprint 5+
        };
        return typeRef.IsNullable ? GrobTypeHelpers.ToNullable(baseType) : baseType;
    }

    /// <summary>
    /// Resolves a function type reference to its kind and structural
    /// <see cref="FunctionTypeDescriptor"/> (D-326). Each parameter and the return resolve
    /// as a signature position does (<see cref="ResolveSignatureType"/>), so a nested
    /// function type carries its inner shape, a struct position its declared name, an array
    /// position its element descriptor and a map position its value descriptor (D-463):
    /// the flat kind alone collapses <c>fn(fn(): int): int</c> and <c>fn(fn(): string): int</c>,
    /// <c>fn(int[]): int</c> and <c>fn(float[]): int</c>, and <c>fn(A): int</c> and
    /// <c>fn(B): int</c>. An unrecognised name in a position resolves to
    /// <see cref="GrobType.Unknown"/> with no diagnostic, as <see cref="ResolveSignatureType"/>
    /// is quiet.
    /// </summary>
    private (GrobType Kind, FunctionTypeDescriptor Descriptor) ResolveFunctionTypeRef(FunctionTypeRef fnRef) {
        int count = fnRef.ParameterTypes.Count;
        var paramTypes = new GrobType[count];
        var paramDescriptors = new FunctionTypeDescriptor?[count];
        var paramIdentities = new PositionIdentity?[count];
        for (int i = 0; i < count; i++) {
            (paramTypes[i], paramDescriptors[i], paramIdentities[i]) = ResolveFunctionTypePosition(fnRef.ParameterTypes[i]);
        }
        (GrobType returnKind, FunctionTypeDescriptor? returnDesc, PositionIdentity? returnIdentity) =
            ResolveFunctionTypePosition(fnRef.ReturnType);
        FunctionTypeDescriptor descriptor = new(paramTypes, returnKind, paramDescriptors, returnDesc) {
            ParameterIdentities = paramIdentities,
            ReturnIdentity = returnIdentity,
        };
        return (fnRef.IsNullable ? GrobType.NullableFunction : GrobType.Function, descriptor);
    }

    /// <summary>One parameter or the return of a function type reference (D-463).</summary>
    private (GrobType Kind, FunctionTypeDescriptor? Descriptor, PositionIdentity? Identity) ResolveFunctionTypePosition(TypeRef typeRef) {
        (GrobType kind, string? namedTypeName, FunctionTypeDescriptor? descriptor, ArrayTypeDescriptor? arrayDesc, MapTypeDescriptor? mapDesc) =
            ResolveSignatureType(typeRef);
        return (kind, descriptor, PositionIdentity.Of(namedTypeName, arrayDesc, mapDesc));
    }

    /// <summary>
    /// Resolves a function parameter or return-type annotation, additionally
    /// recognising user-defined type names as struct kinds (Sprint 6) and returning
    /// the declared name — unlike the static <see cref="ResolveTypeRef"/>, written
    /// before the type registry existed, which maps every user-defined name to
    /// <see cref="GrobType.Unknown"/> (the gap noted at
    /// <see cref="GetStructTypeNameFromDecl"/>'s call site). Quiet, like
    /// <see cref="ResolveTypeRef"/>: an unrecognised name resolves to
    /// <see cref="GrobType.Unknown"/> with no diagnostic — the name has already been
    /// validated (or not) wherever the annotation's owning declaration was itself
    /// checked, so re-validating here on every reference would duplicate E1001.
    /// A function type's positions resolve through this method in turn
    /// (<see cref="ResolveFunctionTypeRef"/>, D-463).
    /// </summary>
    private (GrobType Kind, string? NamedTypeName, FunctionTypeDescriptor? FunctionDescriptor, ArrayTypeDescriptor? ArrayDescriptor, MapTypeDescriptor? MapDescriptor)
            ResolveSignatureType(TypeRef typeRef) {
        if (typeRef is ArrayTypeRef arrayRef) {
            GrobType arrayKind = arrayRef.IsNullable ? GrobType.NullableArray : GrobType.Array;
            return (arrayKind, null, null, ResolveArrayElementDescriptor(arrayRef.ElementType), null);
        }

        if (typeRef is FunctionTypeRef fnRef) {
            (GrobType kind, FunctionTypeDescriptor desc) = ResolveFunctionTypeRef(fnRef);
            return (kind, null, desc, null, null);
        }

        GrobType builtin = ResolveTypeRef(typeRef);
        // Sprint 9 Increment C0b-1: 'map' additionally resolves its value-type descriptor
        // from typeRef.TypeArguments[1] — the same TypeArguments the array branch above
        // has consulted since D-327, now read for the first time on this builtin.
        // D-401: also matches NullableMap ('map<K,V>?') — otherwise a nullable map
        // annotation would silently drop its V descriptor, regressing D-374's typing.
        if (builtin is GrobType.Map or GrobType.NullableMap) return (builtin, null, null, null, ResolveMapValueDescriptor(typeRef));
        if (builtin != GrobType.Unknown) return (builtin, null, null, null, null);

        // D-356: a registered nominal type (guid, date, ...) is a primitive type
        // distinct from string, never constructed via '{ }' braces, so it does not get
        // an ExceptionHierarchy-style TypeDecl/UserTypeInfo/Symbol registration — there
        // is no construction site for that machinery to serve. Its symbol IS a
        // NamespaceDecl (registered from the catalogue, D-342/D-426) so its static
        // constructors (guid.newV4(), date.now(), ...) resolve through the ordinary
        // namespace-call path unchanged; this branch gives the name used in signature
        // position (parameters, fields) the correct Struct + NamedTypeName identity,
        // which is what makes e.g. 'guid == string' fail as an ordinary type mismatch
        // (D-149).
        if (TryResolveRegisteredNamedType(typeRef) is (GrobType namedKind, string namedName)) {
            return (namedKind, namedName, null, null, null);
        }

        if (LookupSymbol(typeRef.Name)?.DeclarationNode is TypeDecl) {
            GrobType structKind = typeRef.IsNullable ? GrobType.NullableStruct : GrobType.Struct;
            return (structKind, typeRef.Name, null, null, null);
        }

        return (GrobType.Unknown, null, null, null, null);
    }

    /// <summary>
    /// D-356/D-426: resolves a plain type-name reference to a nominal type the catalogue
    /// holds (<c>guid</c>, <c>date</c>, ...), returning its
    /// <see cref="GrobType.Struct"/>/<see cref="GrobType.NullableStruct"/> kind and name.
    /// A registered nominal type is a primitive distinct from <c>string</c> whose symbol
    /// is a <c>NamespaceDecl</c> (D-342), not a <c>TypeDecl</c> — it is never
    /// constructed via '{ }' braces, so it carries no ExceptionHierarchy-style
    /// <c>TypeDecl</c>/<c>UserTypeInfo</c> registration. Shared by the signature position
    /// (<see cref="ResolveSignatureType"/>) and the field-annotation position
    /// (<see cref="ResolveNamedFieldType"/>) so the two lookup sites cannot drift.
    /// </summary>
    private (GrobType Kind, string NamedTypeName)? TryResolveRegisteredNamedType(TypeRef typeRef) {
        if (!_catalogue.TryGetNamedType(typeRef.Name, out _)) return null;
        GrobType kind = typeRef.IsNullable ? GrobType.NullableStruct : GrobType.Struct;
        return (kind, typeRef.Name);
    }

    /// <summary>
    /// Resolves an array element type reference to its <see cref="ArrayTypeDescriptor"/>
    /// (D-351) — the flat element kind plus, where the flat kind alone is not enough to
    /// distinguish two element shapes, the element's named-type identity (a user
    /// <c>type</c> or <c>guid</c>, via <see cref="TryGetNamedStructTypeName"/>) or its own
    /// nested array descriptor (a <c>T[][]</c> element). A function-typed element
    /// (<c>(fn(): int)[]</c>) carries its function type, so <c>(fn(): int)[]</c> is told
    /// apart from <c>(fn(): string)[]</c> and an element read out carries its shape (D-463).
    /// Quiet, like <see cref="ResolveSignatureType"/>: an unrecognised element name resolves
    /// to <see cref="GrobType.Unknown"/> with no diagnostic.
    /// </summary>
    private ArrayTypeDescriptor ResolveArrayElementDescriptor(TypeRef elementType) {
        if (elementType is ArrayTypeRef nestedArray) {
            GrobType nestedKind = ResolveTypeRef(nestedArray);
            return new ArrayTypeDescriptor(nestedKind, null, ResolveArrayElementDescriptor(nestedArray.ElementType));
        }

        if (elementType is FunctionTypeRef fnRef) {
            (GrobType functionKind, FunctionTypeDescriptor functionDesc) = ResolveFunctionTypeRef(fnRef);
            return new ArrayTypeDescriptor(functionKind, elementFunctionDescriptor: functionDesc);
        }

        GrobType kind = ResolveTypeRef(elementType);
        if (kind == GrobType.Unknown) {
            string? namedTypeName = TryGetNamedStructTypeName(elementType);
            if (namedTypeName is not null) {
                GrobType structKind = elementType.IsNullable ? GrobType.NullableStruct : GrobType.Struct;
                return new ArrayTypeDescriptor(structKind, namedTypeName);
            }
        }
        return new ArrayTypeDescriptor(kind);
    }

    /// <summary>
    /// Resolves a <c>map&lt;K, V&gt;</c> type reference's value-type argument to its
    /// <see cref="MapTypeDescriptor"/> (Sprint 9 Increment C0b-1) — mirrors
    /// <see cref="ResolveArrayElementDescriptor"/>'s shape and quiet-Unknown-fallback
    /// convention, reading <c>typeRef.TypeArguments[1]</c> (<c>V</c>) rather than an array's
    /// single element type. <see langword="null"/> when <paramref name="typeRef"/> carries
    /// fewer than two type arguments — a bare <c>map</c> annotation with no type arguments,
    /// which stays permissively <see cref="GrobType.Unknown"/>-valued elsewhere, mirroring
    /// the array analogue.
    /// <para>
    /// <c>K</c> (<c>typeRef.TypeArguments[0]</c>) is not validated here — v1 keys are
    /// <c>string</c>-only by decision, and no existing diagnostic covers a non-<c>string</c>
    /// key type-argument (<c>map&lt;int, string&gt;</c>); this is a known, reported gap, not
    /// a silent design choice (see the landing notes for this increment).
    /// </para>
    /// </summary>
    private MapTypeDescriptor? ResolveMapValueDescriptor(TypeRef typeRef) {
        if (typeRef.TypeArguments.Count < 2) return null;
        TypeRef valueType = typeRef.TypeArguments[1];

        if (valueType is ArrayTypeRef arrayRef) {
            GrobType arrayKind = arrayRef.IsNullable ? GrobType.NullableArray : GrobType.Array;
            return new MapTypeDescriptor(arrayKind, null, ResolveArrayElementDescriptor(arrayRef.ElementType));
        }

        if (valueType is FunctionTypeRef fnRef) {
            (GrobType functionKind, FunctionTypeDescriptor functionDesc) = ResolveFunctionTypeRef(fnRef);
            return new MapTypeDescriptor(functionKind, valueFunctionDescriptor: functionDesc);
        }

        GrobType kind = ResolveTypeRef(valueType);
        if (kind == GrobType.Unknown) {
            string? namedTypeName = TryGetNamedStructTypeName(valueType);
            if (namedTypeName is not null) {
                GrobType structKind = valueType.IsNullable ? GrobType.NullableStruct : GrobType.Struct;
                return new MapTypeDescriptor(structKind, namedTypeName);
            }
        }
        return new MapTypeDescriptor(kind);
    }

    /// <summary>
    /// Returns <see langword="true"/> when a value of <paramref name="from"/> can
    /// be used where <paramref name="to"/> is expected.
    /// Rules (D-178, D-014):
    /// <list type="bullet">
    /// <item><description><c>int → float</c> is the only implicit widening conversion.</description></item>
    /// <item><description><c>nil</c> is assignable to any nullable type (<c>T?</c>).</description></item>
    /// <item><description>A non-nullable <c>T</c> is assignable to its nullable counterpart <c>T?</c>.</description></item>
    /// <item><description>A nullable <c>T?</c> is NOT assignable to non-nullable <c>T</c> (requires explicit unwrap via <c>??</c>).</description></item>
    /// </list>
    /// </summary>
    private static bool TypesAreAssignable(GrobType from, GrobType to) {
        if (from == GrobType.Error || to == GrobType.Error) return true; // Error is universal
        if (from == to) return true;
        if (from == GrobType.Int && to == GrobType.Float) return true; // only implicit widening
        // nil is assignable to any nullable type.
        if (from == GrobType.Nil && GrobTypeHelpers.IsNullable(to)) return true;
        // T is assignable to T? (non-null value into nullable slot).
        if (GrobTypeHelpers.ToNullable(from) == to) return true;
        return false;
    }

    /// <summary>
    /// Function-type-aware overload of <see cref="TypesAreAssignable(GrobType,GrobType)"/>.
    /// When both <paramref name="from"/> and <paramref name="to"/> are function types
    /// (<see cref="GrobType.Function"/> or <see cref="GrobType.NullableFunction"/>),
    /// structural identity of the descriptors is required (D-326, invariant assignability).
    /// Nullable widening (<c>fn(): T</c> assignable to <c>(fn(): T)?</c>) is accepted
    /// when the descriptors match. Falls back to the plain overload for all other type pairs.
    /// </summary>
    private static bool TypesAreAssignable(
        GrobType from, GrobType to,
        FunctionTypeDescriptor? fromDesc, FunctionTypeDescriptor? toDesc) {
        if (from == GrobType.Error || to == GrobType.Error) return true;
        bool fromIsFunction = from == GrobType.Function || from == GrobType.NullableFunction;
        bool toIsFunction = to == GrobType.Function || to == GrobType.NullableFunction;
        if (fromIsFunction && toIsFunction)
            return TypesAreAssignable(from, to) &&
                   fromDesc is not null && toDesc is not null &&
                   DescriptorsAreAssignable(fromDesc, toDesc);
        return TypesAreAssignable(from, to);
    }

    /// <summary>
    /// Structural assignability for function-type descriptors (D-326, invariant
    /// assignability). Arity must match exactly; each parameter and the return type
    /// must be the same type position by position (<see cref="PositionAssignable"/>),
    /// descending into nested function descriptors. A <see cref="GrobType.Unknown"/> on either side at any position is
    /// permissive — this is what lets an inferred lambda (whose parameter and body types
    /// are <see cref="GrobType.Unknown"/> in v1) bind to a concrete <c>fn(int): int</c>
    /// annotation, while two fully-concrete descriptors are still compared invariantly.
    /// An Unknown return that carries a <see cref="FunctionTypeDescriptor.ReturnBound"/>,
    /// as a combined shape does where one branch returns a concrete type (D-448 Decision
    /// 7), is compared through its bound on either side: a value's bound must fit the
    /// target, and a value must fit a target's bound, as a binding inferred from a
    /// combined shape holds a reassignment to it.
    /// </summary>
    private static bool DescriptorsAreAssignable(FunctionTypeDescriptor from, FunctionTypeDescriptor to) =>
        ParametersAssignable(from, to) && PositionAssignable(KnownReturn(from), KnownReturn(to));

    /// <summary>
    /// Whether two function types have the same arity and each parameter of
    /// <paramref name="from"/> is the same type as <paramref name="to"/>'s
    /// (<see cref="PositionAssignable"/>), as <see cref="DescriptorsAreAssignable"/> and a
    /// lambda taking a site's type (<see cref="TryAdoptLambda"/>, D-465) both require.
    /// </summary>
    private static bool ParametersAssignable(FunctionTypeDescriptor from, FunctionTypeDescriptor to) {
        if (from.ParameterTypes.Count != to.ParameterTypes.Count) return false;
        for (int i = 0; i < from.ParameterTypes.Count; i++) {
            if (!PositionAssignable(ParameterPosition(from, i), ParameterPosition(to, i))) {
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// One parameter or return of a function type, as the comparison reads it: its kind,
    /// its nested function shape and its identity (D-463), <see cref="PositionIdentity.None"/>
    /// where it carries none.
    /// </summary>
    private readonly record struct ShapePosition(GrobType Type, FunctionTypeDescriptor? Shape, PositionIdentity Identity);

    private static ShapePosition ParameterPosition(FunctionTypeDescriptor descriptor, int index) =>
        new(descriptor.ParameterTypes[index], descriptor.ParameterDescriptorAt(index),
            descriptor.ParameterIdentityAt(index) ?? PositionIdentity.None);

    /// <summary>
    /// A lambda literal's result, checked once at the site that types it
    /// (<see cref="LambdaResultsFit"/>, D-465), is a value the lambda produces, so it is
    /// checked as a value against the return it is given: <c>int</c> for <c>float</c>,
    /// <c>T</c> or <c>nil</c> for <c>T?</c> pass, as they do for any value. A struct, array
    /// or map result is checked by the identity a value of it is checked by
    /// (<see cref="IdentityAssignableAsValue"/>, D-463). A function-typed return with a
    /// tracked shape is compared result by result instead, so a function result reaching
    /// here meets a return whose shape is not tracked and is refused.
    /// </summary>
    private static bool ResultAssignableAsValue(ShapePosition from, ShapePosition to) {
        if (from.Type == GrobType.Unknown || to.Type == GrobType.Unknown) return true;
        if (!TypesAreAssignable(from.Type, to.Type)) return false;
        bool fromIsFunction = from.Type == GrobType.Function || from.Type == GrobType.NullableFunction;
        bool toIsFunction = to.Type == GrobType.Function || to.Type == GrobType.NullableFunction;
        if (fromIsFunction && toIsFunction)
            return from.Shape is not null && to.Shape is not null && DescriptorsAreAssignable(from.Shape, to.Shape);
        return IdentityAssignableAsValue(to.Type, from.Identity, to.Identity);
    }

    /// <summary>
    /// A descriptor's return as far as it is known: the bound where the return is Unknown
    /// and carries one, the return type, nested shape and identity otherwise.
    /// </summary>
    private static ShapePosition KnownReturn(FunctionTypeDescriptor descriptor) =>
        descriptor.ReturnBound is { } bound
            ? new(bound, descriptor.ReturnBoundDescriptor, descriptor.ReturnBoundIdentity ?? PositionIdentity.None)
            : new(descriptor.ReturnType, descriptor.ReturnDescriptor, descriptor.ReturnIdentity ?? PositionIdentity.None);

    /// <summary>
    /// One parameter or return position of two function types, compared invariantly
    /// (D-326, D-461): the two kinds must be the same, so none of the conversions a plain
    /// value gets applies here, neither <c>int</c> to <c>float</c> nor <c>T</c> to
    /// <c>T?</c> nor <c>nil</c> to <c>T?</c>. A call through the target passes arguments
    /// and reads a result as the target's types, and the value behind it reads and writes
    /// its own; a widened position would hand the value a <c>float</c> where it reads an
    /// <c>int</c>. A function-typed position is then compared through its nested shapes, and
    /// an array, struct or map position through its identity (<see cref="IdentitiesAreSame"/>,
    /// D-463). <see cref="GrobType.Unknown"/> on either side is permissive, as an inferred
    /// lambda's positions are, and <see cref="GrobType.Error"/> is universal so a failure
    /// already reported does not cascade.
    /// </summary>
    private static bool PositionAssignable(ShapePosition from, ShapePosition to) {
        if (from.Type is GrobType.Unknown or GrobType.Error || to.Type is GrobType.Unknown or GrobType.Error) return true;
        if (from.Type != to.Type) return false;
        if (from.Type is GrobType.Function or GrobType.NullableFunction) {
            return from.Shape is not null && to.Shape is not null && DescriptorsAreAssignable(from.Shape, to.Shape);
        }
        return IdentitiesAreSame(from.Type, from.Identity, to.Identity);
    }

    /// <summary>
    /// Two identities of a function type's position of kind <paramref name="kind"/>,
    /// compared invariantly (D-463): a struct position must name the same declared type, the
    /// <c>GrobError</c> hierarchy's subtyping included in the refusal, and an array or a map
    /// position must have the same element or value type, which is
    /// <see cref="ArrayElementAssignable"/> or <see cref="MapValueAssignable"/> holding both
    /// ways. A side whose identity is not known, as an unresolved name leaves it, is
    /// permissive, as an Unknown kind is.
    /// </summary>
    private static bool IdentitiesAreSame(GrobType kind, PositionIdentity from, PositionIdentity to) => kind switch {
        GrobType.Struct or GrobType.NullableStruct =>
            from.NamedTypeName is null || to.NamedTypeName is null ||
            string.Equals(from.NamedTypeName, to.NamedTypeName, StringComparison.Ordinal),
        GrobType.Array or GrobType.NullableArray =>
            ArrayElementAssignable(from.ArrayDescriptor, to.ArrayDescriptor) &&
            ArrayElementAssignable(to.ArrayDescriptor, from.ArrayDescriptor),
        GrobType.Map or GrobType.NullableMap =>
            MapValueAssignable(from.MapDescriptor, to.MapDescriptor) &&
            MapValueAssignable(to.MapDescriptor, from.MapDescriptor),
        _ => true,
    };

    /// <summary>
    /// The identity of a lambda's result checked against the return it is given, as a value
    /// of the return's kind <paramref name="kind"/> is checked (D-463): a struct by name, a
    /// <c>GrobError</c> subtype admitted for an ancestor (<see cref="StructNameAssignable"/>),
    /// and an array or a map by its element or value type, one way. A side whose identity
    /// is not known is permissive.
    /// </summary>
    private static bool IdentityAssignableAsValue(GrobType kind, PositionIdentity from, PositionIdentity to) => kind switch {
        GrobType.Struct or GrobType.NullableStruct =>
            from.NamedTypeName is null || to.NamedTypeName is null ||
            StructNameAssignable(from.NamedTypeName, to.NamedTypeName),
        GrobType.Array or GrobType.NullableArray => ArrayElementAssignable(from.ArrayDescriptor, to.ArrayDescriptor),
        GrobType.Map or GrobType.NullableMap => MapValueAssignable(from.MapDescriptor, to.MapDescriptor),
        _ => true,
    };

    /// <summary>
    /// Whether a value of the struct named <paramref name="valueName"/> may be used where the
    /// struct named <paramref name="targetName"/> is expected: the same name, or a
    /// <c>GrobError</c> hierarchy subtype of it (D-284), mirroring <c>catch</c>'s subtype
    /// matching. Shared by <see cref="IsStructNominalMismatch"/> and a lambda's result.
    /// </summary>
    private static bool StructNameAssignable(string valueName, string targetName) =>
        string.Equals(valueName, targetName, StringComparison.Ordinal) ||
        (ExceptionHierarchy.IsHierarchyMember(targetName) &&
         ExceptionHierarchy.IsHierarchyMember(valueName) &&
         ExceptionHierarchy.IsSubtypeOf(valueName, targetName));

    /// <summary>
    /// Two function types an array element or a map value carries (D-463): either side
    /// with no tracked shape is permissive, as a missing array descriptor is, and two shapes
    /// are compared as two function types are.
    /// </summary>
    private static bool ElementShapesAssignable(FunctionTypeDescriptor? from, FunctionTypeDescriptor? to) =>
        from is null || to is null || DescriptorsAreAssignable(from, to);

    /// <summary>
    /// Returns <see langword="true"/> when an array value described by
    /// <paramref name="from"/> can be used where an array of element descriptor
    /// <paramref name="to"/> is expected (D-351). Element types are invariant — unlike
    /// scalar assignability, no <c>int → float</c> widening — because an array is a
    /// reference to shared, mutable storage whose elements keep their original runtime
    /// representation; a value read back out under a widened static type would
    /// misrepresent its actual <c>GrobValueKind</c>. Either descriptor missing (the
    /// element type could not be determined — an empty literal with no annotation, a
    /// value that flowed through <see cref="GrobType.Unknown"/>) stays permissive,
    /// mirroring how an <see cref="GrobType.Unknown"/> scalar is already treated
    /// elsewhere, and so does an <see cref="GrobType.Error"/> element, a literal whose
    /// elements disagreed having reported that already (D-464). Recurses into the nested
    /// descriptor for a <c>T[][]</c> element, and compares a function-typed element's shapes
    /// as two function types are (D-463), so a <c>(fn(int): int)[]</c> is not a
    /// <c>(fn(float): float)[]</c>.
    /// </summary>
    private static bool ArrayElementAssignable(ArrayTypeDescriptor? from, ArrayTypeDescriptor? to) {
        if (from is null || to is null) return true;
        if (from.ElementKind is GrobType.Unknown or GrobType.Error || to.ElementKind is GrobType.Unknown or GrobType.Error) return true;
        if (from.ElementKind != to.ElementKind) return false;
        if (to.ElementNamedTypeName is not null && from.ElementNamedTypeName != to.ElementNamedTypeName) return false;
        return to.ElementKind switch {
            GrobType.Array or GrobType.NullableArray =>
                ArrayElementAssignable(from.ElementArrayDescriptor, to.ElementArrayDescriptor),
            GrobType.Function or GrobType.NullableFunction =>
                ElementShapesAssignable(from.ElementFunctionDescriptor, to.ElementFunctionDescriptor),
            _ => true,
        };
    }

    /// <summary>
    /// Sprint 9 Increment C0b-1: the value-identity counterpart of
    /// <see cref="ArrayElementAssignable"/> for <c>map&lt;string, V&gt;</c> — decides whether
    /// a map whose value descriptor is <paramref name="from"/> is assignable where a map with
    /// value descriptor <paramref name="to"/> is expected. Mirrors the array helper's
    /// permissive-on-missing/Unknown shape (an unresolved or bare map stays permissive,
    /// exactly as a bare array does), then compares the value's flat kind, its struct/guid
    /// nominal name and, for a <c>map&lt;string, T[]&gt;</c> value, its nested array element
    /// descriptor, or for a <c>map&lt;string, fn(int): int&gt;</c> value its function shape
    /// (D-463).
    /// </summary>
    private static bool MapValueAssignable(MapTypeDescriptor? from, MapTypeDescriptor? to) {
        if (from is null || to is null) return true;
        if (from.ValueKind == GrobType.Unknown || to.ValueKind == GrobType.Unknown) return true;
        if (from.ValueKind != to.ValueKind) return false;
        if (to.ValueNamedTypeName is not null && from.ValueNamedTypeName != to.ValueNamedTypeName) return false;
        return to.ValueKind switch {
            GrobType.Array or GrobType.NullableArray =>
                ArrayElementAssignable(from.ValueArrayDescriptor, to.ValueArrayDescriptor),
            GrobType.Function or GrobType.NullableFunction =>
                ElementShapesAssignable(from.ValueFunctionDescriptor, to.ValueFunctionDescriptor),
            _ => true,
        };
    }

    /// <summary>
    /// Whether <paramref name="value"/>, of a kind already known assignable to
    /// <paramref name="targetKind"/>, has the array element type or the map value type the
    /// target records (D-464): the one check every store of an array or a map shares, a
    /// binding's initialiser, an assignment to a binding or a field, a field's value and
    /// default, an argument, a parameter's default and a return. It is
    /// <see cref="ArrayElementAssignable"/> or <see cref="MapValueAssignable"/>, so the
    /// rule is the binding's own, widening and permissiveness included. A target of any other
    /// kind has no such identity.
    /// </summary>
    private bool CollectionIdentityAssignable(
            GrobType targetKind, ArrayTypeDescriptor? targetArray, MapTypeDescriptor? targetMap, Expression value) =>
        targetKind switch {
            GrobType.Array or GrobType.NullableArray => ArrayElementAssignableAtSite(value, targetArray),
            GrobType.Map or GrobType.NullableMap => MapValueAssignable(MapDescriptorOf(value), targetMap),
            _ => true,
        };

    /// <summary>
    /// Returns <see cref="ErrorCatalog.E0104"/> when a nullable value is assigned
    /// to a non-nullable target, otherwise <see cref="ErrorCatalog.E0001"/>.
    /// </summary>
    private static ErrorDescriptor PickAssignabilityError(GrobType from, GrobType to) =>
        GrobTypeHelpers.IsNullable(from) && !GrobTypeHelpers.IsNullable(to)
            ? ErrorCatalog.E0104
            : ErrorCatalog.E0001;

    /// <summary>
    /// Returns <see langword="true"/> when both operand types are numeric
    /// (<c>int</c> or <c>float</c> or mixed).
    /// </summary>
    private static bool BothNumeric(GrobType left, GrobType right) =>
        (left == GrobType.Int || left == GrobType.Float) &&
        (right == GrobType.Int || right == GrobType.Float);

    /// <summary>
    /// True when either operand is the <c>nil</c> literal. The <c>nil</c> literal is
    /// comparable against any operand under <c>==</c>/<c>!=</c> (§20: <c>x == nil</c>
    /// resolves to bool — <c>false</c> when <c>x</c> is non-nil). This is the canonical
    /// nil check (<c>x == nil</c> / <c>x != nil</c>, either order) that flow-sensitive
    /// narrowing keys off, and it also holds for a value already narrowed to its
    /// non-nullable type inside an enclosing guard. <c>nil == nil</c> is already
    /// accepted by the same-type rule before this is reached.
    /// </summary>
    private static bool IsNilComparison(GrobType left, GrobType right) =>
        left == GrobType.Nil || right == GrobType.Nil;

    private static bool IsComparisonOperator(BinaryOperator op) => op switch {
        BinaryOperator.Equal or BinaryOperator.NotEqual or
        BinaryOperator.Less or BinaryOperator.LessEqual or
        BinaryOperator.Greater or BinaryOperator.GreaterEqual => true,
        _ => false,
    };

    /// <summary>Looks up <paramref name="name"/> in the scope stack, inner-most first.</summary>
    private Symbol? LookupSymbol(string name) {
        foreach (Dictionary<string, Symbol> scope in _scopes) {
            if (scope.TryGetValue(name, out Symbol? symbol)) return symbol;
        }
        return null;
    }

    // -----------------------------------------------------------------------
    // Reserved identifiers (D-320, generalised from D-282).
    //
    // 'formatAs' and 'select' lex as ordinary identifiers and stay legal as member
    // names after '.', but they may not be bound by user code — a field, parameter,
    // local or function name. Both names consult this single set so the rule cannot
    // diverge. 'formatAs' additionally carries a bare-member rule (D-282); 'select'
    // does not — it is an ordinary method.
    // -----------------------------------------------------------------------
    private static readonly HashSet<string> _reservedIdentifiers =
        new(StringComparer.Ordinal) { "formatAs", "select" };

    /// <summary>
    /// Emits <see cref="ErrorCatalog.E1103"/> when <paramref name="name"/> is a
    /// reserved identifier used as a binding name. Called at every binding-declaration
    /// site — local, function name, parameter and type field.
    /// </summary>
    private void CheckReservedBindingName(string name, SourceRange range) {
        if (_reservedIdentifiers.Contains(name)) {
            EmitError(ErrorCatalog.E1103,
                $"'{name}' is a reserved identifier and cannot be used as a binding name. "
              + "Rename the binding.",
                range);
        }
    }

    /// <summary>
    /// Pass-1 registration of a top-level value binding as a provisional placeholder
    /// (D-321, D-324). Skips when the name is already bound by any symbol — a
    /// non-provisional one (an earlier-finalised binding), an fn/type provisional, or
    /// an earlier value-binding provisional — so the first declaration stays
    /// authoritative. A later duplicate must not overwrite the first: phase 1.5 resolves
    /// the first binding's type and pass 2 reports the duplicate as E1102 at the later
    /// declaration. Overwriting would let a forward reference resolve against the wrong
    /// (later) type and emit a bogus cascade before the E1102.
    /// </summary>
    private void RegisterProvisionalValueBinding(string name, SourceLocation declaredAt, AstNode declarationNode) {
        if (_scopes.Peek().ContainsKey(name)) return;
        RegisterSymbol(name, GrobType.Unknown, declaredAt, declarationNode, provisional: true);
    }

    /// <summary>
    /// Pass-1 registration of a top-level <c>type</c> declaration as a provisional
    /// placeholder (D-324), mirroring <see cref="RegisterProvisionalValueBinding"/>.
    /// Skips when the name already carries a REAL (non-provisional) symbol — a
    /// Sprint 7 exception-hierarchy type (<see cref="RegisterExceptionHierarchy"/>)
    /// — so pass 2's <see cref="FinalizeTopLevelBinding"/> still sees that real
    /// entry and reports E1102 at the user's declaration, exactly as it already
    /// does for two colliding user <c>type</c> declarations. Without this guard
    /// this loop would unconditionally overwrite the real symbol with a
    /// provisional one referencing the user's node, and the collision would never
    /// be reported — confirmed empirically: prior to this guard, the equivalent
    /// unconditional overwrite already let a user <c>fn print() { }</c> silently
    /// shadow the built-in with zero diagnostics (a pre-existing gap this guard
    /// does not extend to <c>FnDecl</c>; that is a separate, unrelated fix).
    /// </summary>
    private void RegisterProvisionalTypeBinding(string name, SourceLocation declaredAt, AstNode declarationNode) {
        if (_scopes.Peek().TryGetValue(name, out Symbol? existing) && !existing.Provisional) return;
        RegisterSymbol(name, GrobType.Unknown, declaredAt, declarationNode, provisional: true);
    }

    /// <summary>
    /// Bundles a symbol's optional type-identity metadata — the function-type descriptor
    /// and/or named-struct-type name(s) that travel alongside a symbol's bare <see
    /// cref="GrobType"/> tag — into a single <see cref="RegisterSymbol"/> parameter. Keeps
    /// the parameter count under the analyser bar (S107) as the set of identity channels
    /// has grown (D-326 function descriptors, Sprint 6 struct names, Sprint 8 Increment
    /// E's array-element struct name).
    /// </summary>
    private readonly record struct SymbolTypeIdentity(
        FunctionTypeDescriptor? FunctionDescriptor = null,
        string? NamedStructTypeName = null,
        ArrayTypeDescriptor? ArrayDescriptor = null,
        MapTypeDescriptor? MapDescriptor = null);

    private void RegisterSymbol(string name, GrobType type, SourceLocation declaredAt, AstNode declarationNode,
                               bool provisional = false, SymbolTypeIdentity typeIdentity = default, bool isParameter = false) {
        _scopes.Peek()[name] = new Symbol {
            Name = name,
            Type = type,
            DeclaredAt = declaredAt,
            DeclarationNode = declarationNode,
            Provisional = provisional,
            IsParameter = isParameter,
            FunctionDescriptor = typeIdentity.FunctionDescriptor,
            NamedStructTypeName = typeIdentity.NamedStructTypeName,
            ArrayDescriptor = typeIdentity.ArrayDescriptor,
            MapDescriptor = typeIdentity.MapDescriptor,
        };
    }

    /// <summary>
    /// Resolves <paramref name="typeRef"/>'s named-user-type identity when it denotes a
    /// registered <c>type</c> declaration or a named type the catalogue holds
    /// (D-356, D-426) — the name-only counterpart of <see cref="ResolveSignatureType"/>'s
    /// catalogue/<c>TypeDecl</c> arms, kept
    /// separate rather than threaded through that method's widely-consumed return tuple
    /// (Sprint 8 Increment E, <c>formatAs</c>). Also used by
    /// <see cref="ResolveArrayElementDescriptor"/> (D-351) to resolve a <c>T[]</c>
    /// element's named-type identity for <see cref="Symbol.ArrayDescriptor"/> — nested
    /// arrays/function types have no direct name here and resolve their own kind instead.
    /// </summary>
    private string? TryGetNamedStructTypeName(TypeRef typeRef) {
        if (typeRef is ArrayTypeRef or FunctionTypeRef) return null;
        if (ResolveTypeRef(typeRef) != GrobType.Unknown) return null;
        if (_catalogue.TryGetNamedType(typeRef.Name, out _)) return typeRef.Name;
        return LookupSymbol(typeRef.Name)?.DeclarationNode is TypeDecl ? typeRef.Name : null;
    }

    /// <summary>
    /// Finalises a pass-1 provisional top-level entry as a real binding (D-324). When
    /// a real (non-provisional) binding already exists for <paramref name="name"/>,
    /// emits <see cref="ErrorCatalog.E1102"/> at <paramref name="range"/> and leaves the
    /// existing binding in place. Otherwise registers the symbol as real. The note in the
    /// message carries the prior declaration's line so the user can locate both
    /// declarations.
    /// </summary>
    private void FinalizeTopLevelBinding(
        string name, GrobType type, SourceLocation declaredAt, AstNode declarationNode, SourceRange range,
        SymbolTypeIdentity typeIdentity = default) {
        // Sprint 8 Increment E: 'formatAs' is both a reserved identifier (E1103, D-320) and
        // a pre-registered NamespaceDecl symbol (D-342) — the first reserved identifier to
        // be a namespace ('select' is reserved but not a namespace). Skipping the collision
        // check here avoids a redundant E1102 alongside E1103 for e.g. 'fn formatAs() {}';
        // the reserved-name diagnostic alone already fully explains the error.
        if (!_reservedIdentifiers.Contains(name) &&
                _scopes.Peek().TryGetValue(name, out Symbol? existing) && !existing.Provisional) {
            EmitError(ErrorCatalog.E1102,
                $"'{name}' is already declared in this scope (first declared at line {existing.DeclaredAt.Line}).",
                range);
            return;
        }
        RegisterSymbol(name, type, declaredAt, declarationNode, typeIdentity: typeIdentity);
    }

    /// <summary>
    /// Updates the type of an existing provisional symbol while keeping
    /// <see cref="Symbol.Provisional"/> <see langword="true"/>. Called by phase 1.5
    /// after the type of a top-level value binding has been inferred in dependency
    /// order (D-323). The symbol remains provisional so that pass 2's E1102 guard
    /// still permits re-registration when it finalises the binding.
    /// No-ops when the existing symbol is non-provisional (e.g. an fn or type
    /// declaration whose name is re-used by a value binding — pass 2 handles E1102).
    /// <para>
    /// Takes the whole <see cref="SymbolTypeIdentity"/> rather than a bare
    /// <see cref="FunctionTypeDescriptor"/>: a provisional symbol that drops its
    /// side-channel descriptor degrades to a flat kind, so a function body checked before
    /// the binding is finalised sees e.g. a <c>map</c>'s value type as
    /// <see cref="GrobType.Unknown"/> and silently skips every value-type check (D-376).
    /// </para>
    /// </summary>
    private void UpdateProvisionalType(string name, GrobType type, SymbolTypeIdentity typeIdentity = default) {
        if (!_scopes.Peek().TryGetValue(name, out Symbol? existing)) return;
        if (!existing.Provisional) return;
        RegisterSymbol(name, type, existing.DeclaredAt, existing.DeclarationNode,
            provisional: true, typeIdentity: typeIdentity);
    }

    /// <summary>Emits an error diagnostic and returns <see cref="GrobType.Error"/>.</summary>
    private GrobType EmitErrorAndReturn(ErrorDescriptor descriptor, string message, SourceRange range) {
        _diagnostics.Add(Diagnostic.Of(descriptor, range, message));
        return GrobType.Error;
    }

    private void EmitError(ErrorDescriptor descriptor, string message, SourceRange range) {
        _diagnostics.Add(Diagnostic.Of(descriptor, range, message));
    }

    private static string TypeName(GrobType type) => type switch {
        GrobType.Int => "int",
        GrobType.Float => "float",
        GrobType.String => "string",
        GrobType.Bool => "bool",
        GrobType.Nil => "nil",
        GrobType.Error => "<error>",
        GrobType.NullableInt => "int?",
        GrobType.NullableFloat => "float?",
        GrobType.NullableString => "string?",
        GrobType.NullableBool => "bool?",
        GrobType.Array => "array",
        GrobType.Map => "map",
        GrobType.NullableMap => "map?",
        GrobType.Function => "fn",
        GrobType.NullableFunction => "fn?",
        GrobType.NullableArray => "array?",
        GrobType.Struct => "struct",
        GrobType.NullableStruct => "struct?",
        GrobType.AnonStruct => "struct",
        GrobType.NullableAnonStruct => "struct?",
        _ => "unknown",
    };

    private static string OperatorSymbol(BinaryOperator op) => op switch {
        BinaryOperator.Add => "+",
        BinaryOperator.Subtract => "-",
        BinaryOperator.Multiply => "*",
        BinaryOperator.Divide => "/",
        BinaryOperator.Modulo => "%",
        BinaryOperator.Equal => "==",
        BinaryOperator.NotEqual => "!=",
        BinaryOperator.Less => "<",
        BinaryOperator.LessEqual => "<=",
        BinaryOperator.Greater => ">",
        BinaryOperator.GreaterEqual => ">=",
        BinaryOperator.And => "&&",
        BinaryOperator.Or => "||",
        BinaryOperator.NilCoalesce => "??",
        _ => "?",
    };
}
