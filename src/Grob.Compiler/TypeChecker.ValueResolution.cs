using Grob.Compiler.Ast;
using Grob.Compiler.Ast.Declarations;
using Grob.Compiler.Ast.Expressions;
using Grob.Compiler.Ast.Statements;
using Grob.Core;

namespace Grob.Compiler;

public sealed partial class TypeChecker {
    // -----------------------------------------------------------------------
    // Phase 1.5 — top-level value-binding type resolution (D-323).
    //
    // After pass-1 registration every top-level value binding sits in the symbol
    // table with GrobType.Unknown as a provisional placeholder. Phase 1.5 walks
    // the bindings in initialiser-dependency order using a DFS (mirroring §17.1's
    // type-field cycle detection) and updates each placeholder to the binding's
    // actual inferred type before pass 2 validates function bodies.
    //
    // Key invariant: UpdateProvisionalType keeps Provisional=true, so pass 2's
    // E1102 guard (which skips re-registration for provisional entries) still works.
    //
    // Dependency edges: only unannotated bindings contribute value-type dep edges.
    // An annotated binding (readonly a: int := expr) is resolved from its annotation
    // regardless of expr's type — no dep edge on the initialisers of identifiers
    // referenced by expr. This means annotated mutual cycles are structurally fine
    // for the type checker; they surface at runtime as E5902.
    // -----------------------------------------------------------------------

    private enum BindingResolutionColor { Unvisited, Visiting, Visited }

    private void ResolveTopLevelValueBindingTypes(CompilationUnit unit) {
        Dictionary<string, AstNode> bindings = [];
        foreach (AstNode item in unit.TopLevel) {
            string? name = item switch {
                ReadonlyDecl ro => ro.Name,
                VarDeclStmt vd => vd.Name,
                _ => null,
            };
            // Keep the first declaration for a duplicated name authoritative — it is
            // the one pass 1 registered and pass 2 finalises (PR #92 review). A later
            // duplicate is reported as E1102 and must not displace the first's type.
            if (name is not null) bindings.TryAdd(name, item);
        }

        if (bindings.Count == 0) return;

        HashSet<string> nameSet = new(bindings.Keys, StringComparer.Ordinal);
        Dictionary<string, BindingResolutionColor> colors = new(StringComparer.Ordinal);
        foreach (string name in bindings.Keys) {
            colors[name] = BindingResolutionColor.Unvisited;
        }

        foreach (string name in bindings.Keys) {
            if (colors[name] == BindingResolutionColor.Unvisited) {
                ResolveValueBindingType(name, bindings, nameSet, colors);
            }
        }
    }

    private void ResolveValueBindingType(
        string name,
        Dictionary<string, AstNode> bindings,
        HashSet<string> nameSet,
        Dictionary<string, BindingResolutionColor> colors) {

        colors[name] = BindingResolutionColor.Visiting;

        HashSet<string> deps = ExtractTypeDependencies(bindings[name], nameSet);

        foreach (string dep in deps) {
            if (colors[dep] == BindingResolutionColor.Unvisited) {
                ResolveValueBindingType(dep, bindings, nameSet, colors);
            } else if (colors[dep] == BindingResolutionColor.Visiting) {
                // Back-edge: unannotated mutual cycle — type unresolvable at compile time.
                SourceRange range = GetBindingRange(bindings[name]);
                _diagnostics.Add(Diagnostic.Of(
                    ErrorCatalog.E0303,
                    range,
                    $"Top-level value binding '{name}' has a circular type dependency through '{dep}'. "
                  + "Add a type annotation to break the cycle, or restructure the initialisers."));
                UpdateProvisionalType(name, GrobType.Error);
                UpdateProvisionalType(dep, GrobType.Error);
                colors[name] = BindingResolutionColor.Visited;
                return;
            }
            // Visited: already resolved — nothing to do.
        }

        (GrobType resolvedType, SymbolTypeIdentity identity) = SilentInferTypeFromBinding(bindings[name]);
        UpdateProvisionalType(name, resolvedType, identity);
        colors[name] = BindingResolutionColor.Visited;
    }

    /// <summary>
    /// Returns the set of top-level value-binding names that <paramref name="binding"/>
    /// directly depends on for type resolution. Returns an empty set for annotated
    /// bindings — their type is taken from the annotation regardless of the initialiser.
    /// </summary>
    private static HashSet<string> ExtractTypeDependencies(AstNode binding, HashSet<string> nameSet) {
        TypeRef? annotation = binding switch {
            ReadonlyDecl ro => ro.AnnotatedType,
            VarDeclStmt vd => vd.AnnotatedType,
            _ => null,
        };
        if (annotation is not null) return [];

        Expression? initializer = binding switch {
            ReadonlyDecl ro => ro.Value,
            VarDeclStmt vd => vd.Initializer,
            _ => null,
        };
        if (initializer is null) return [];

        HashSet<string> deps = new(StringComparer.Ordinal);
        CollectDependencies(initializer, nameSet, deps);
        return deps;
    }

    private static void CollectDependencies(Expression expr, HashSet<string> nameSet, HashSet<string> deps) {
        switch (expr) {
            case IdentifierExpr id when nameSet.Contains(id.Name):
                deps.Add(id.Name);
                break;
            case BinaryExpr bin:
                CollectDependencies(bin.Left, nameSet, deps);
                CollectDependencies(bin.Right, nameSet, deps);
                break;
            case UnaryExpr un:
                CollectDependencies(un.Operand, nameSet, deps);
                break;
            case GroupingExpr grp:
                CollectDependencies(grp.Inner, nameSet, deps);
                break;
            case TernaryExpr tern:
                CollectDependencies(tern.Condition, nameSet, deps);
                CollectDependencies(tern.Then, nameSet, deps);
                CollectDependencies(tern.Else, nameSet, deps);
                break;
            case CallExpr:
                // A call result's type comes from the callee's declared return type
                // (D-323), not from its arguments. Recursing into arguments would
                // forge a false value-type dependency edge and report a bogus E0303
                // for cycles that only close through a call argument; those surface at
                // runtime as E5902 instead (PR #92 review).
                break;
            case StructConstructionExpr sc:
                foreach (FieldInit fi in sc.Fields)
                    CollectDependencies(fi.Value, nameSet, deps);
                break;
            case AnonStructExpr anon:
                foreach (FieldInit fi in anon.Fields)
                    CollectDependencies(fi.Value, nameSet, deps);
                break;
        }
    }

    /// <summary>
    /// Infers a top-level value binding's provisional type and the side-channel descriptors
    /// that carry its type identity. The <see cref="MapTypeDescriptor"/> is resolved straight
    /// from the syntactic <c>map&lt;K, V&gt;</c> type-argument list — of the annotation, or of a
    /// map-literal initialiser — rather than via <c>MapDescriptorOf</c>, because phase 1.5 runs
    /// before pass 2 has visited the literal and recorded it (D-376).
    /// </summary>
    private (GrobType, SymbolTypeIdentity) SilentInferTypeFromBinding(AstNode binding) {
        TypeRef? annotation = binding switch {
            ReadonlyDecl ro => ro.AnnotatedType,
            VarDeclStmt vd => vd.AnnotatedType,
            _ => null,
        };
        Expression? initializer = binding switch {
            ReadonlyDecl ro => ro.Value,
            VarDeclStmt vd => vd.Initializer,
            _ => null,
        };

        GrobType initType = initializer is not null ? SilentInferType(initializer) : GrobType.Unknown;
        MapTypeDescriptor? initMapDesc = SilentMapDescriptorOf(initializer);

        if (annotation is null) return (initType, new(MapDescriptor: initMapDesc));

        // A function type annotation resolves to GrobType.Function with its structural
        // descriptor rather than Unknown. The static ResolveTypeRef path does not handle
        // FunctionTypeRef and would cause forward-reference bindings annotated with a
        // function type to stay Unknown through phase 1.5 (D-326). Pass 1 has registered
        // every type name, so the positions resolve their identities too (D-463).
        (GrobType annotated, FunctionTypeDescriptor? desc) = annotation is FunctionTypeRef fnRef
            ? ResolveFunctionTypeRef(fnRef)
            : (ResolveTypeRef(annotation), null);
        if (annotated == GrobType.Unknown) return (initType, new(MapDescriptor: initMapDesc));
        if (initType == GrobType.Error) return (GrobType.Error, default);

        // An array annotation carries its element type, a struct's name, a function's shape and
        // a nested array's own element at every depth, as pass 2 resolves it, so a function
        // declared above the binding reads `xs[0]` as the annotation's element (D-464).
        SymbolTypeIdentity identity = new(FunctionDescriptor: desc,
                                          ArrayDescriptor: annotation is ArrayTypeRef arrayRef
                                              ? ResolveArrayElementDescriptor(arrayRef.ElementType)
                                              : null,
                                          MapDescriptor: ResolveMapValueDescriptor(annotation) ?? initMapDesc);
        if (initType == GrobType.Unknown) return (annotated, identity);
        if (TypesAreAssignable(initType, annotated)) return (annotated, identity);
        return (GrobType.Error, default);
    }

    /// <summary>
    /// The phase-1.5 counterpart of <c>MapDescriptorOf</c>'s literal tier — resolves a map
    /// literal's value descriptor from its own type-argument list, with no dependency on
    /// pass-2 state (D-376).
    /// </summary>
    private MapTypeDescriptor? SilentMapDescriptorOf(Expression? expr) => expr switch {
        MapLiteralExpr literal => ResolveMapValueDescriptor(literal.TypeArguments),
        GroupingExpr grp => SilentMapDescriptorOf(grp.Inner),
        // D-404 bonus fix: the NilCoalesce/ternary/switch arms MapDescriptorOf's pass-2
        // counterpart already carries (TypeChecker.cs) — first-non-null in source order.
        // Phase 1.5 runs before pass 2, so this recurses on syntax alone, same as every
        // other arm here; no dependency on pass-2 state either.
        // D-464: a call to a declared function carries the value type of its declared map
        // return, so a function declared above `g := strings()` that returns `g` is checked
        // against its own return type, as a call's result is trusted to carry it. An
        // identifier carries the descriptor its provisional symbol holds, which dependency
        // resolution has set before this binding is resolved, so `alias := g` keeps it too;
        // a map whose value type is not known stays permissive.
        CallExpr { Callee: IdentifierExpr callee } =>
            LookupSymbol(callee.Name)?.DeclarationNode is FnDecl fn ? ResolveMapValueDescriptor(fn.ReturnType) : null,
        IdentifierExpr id => LookupSymbol(id.Name)?.MapDescriptor,
        BinaryExpr { Operator: BinaryOperator.NilCoalesce } binary =>
            SilentMapDescriptorOf(binary.Left) ?? SilentMapDescriptorOf(binary.Right),
        TernaryExpr t => SilentMapDescriptorOf(t.Then) ?? SilentMapDescriptorOf(t.Else),
        SwitchExprNode sw => sw.Arms.Select(a => SilentMapDescriptorOf(a.Result)).FirstOrDefault(d => d is not null),
        _ => null,
    };

    private GrobType SilentInferType(Expression expr) => expr switch {
        IntLiteralExpr => GrobType.Int,
        FloatLiteralExpr => GrobType.Float,
        StringLiteralExpr => GrobType.String,
        RawStringLiteralExpr => GrobType.String,
        InterpolatedStringExpr => GrobType.String,
        BoolLiteralExpr => GrobType.Bool,
        NilLiteralExpr => GrobType.Nil,
        IdentifierExpr id => LookupSymbol(id.Name)?.Type ?? GrobType.Unknown,
        // D-376: without this arm a map-literal binding stays Unknown through phase 1.5, so a
        // function declared above it sees the whole binding — not merely its value type — as
        // Unknown.
        MapLiteralExpr => GrobType.Map,
        CallExpr call => SilentInferCallType(call),
        BinaryExpr bin => SilentInferBinaryType(bin),
        UnaryExpr un => SilentInferUnaryType(un),
        GroupingExpr grp => SilentInferType(grp.Inner),
        TernaryExpr tern => SilentUnifyTypes(SilentInferType(tern.Then), SilentInferType(tern.Else)),
        _ => GrobType.Unknown,
    };

    private GrobType SilentInferCallType(CallExpr call) {
        if (call.Callee is not IdentifierExpr callee) return GrobType.Unknown;
        Symbol? sym = LookupSymbol(callee.Name);
        if (sym?.DeclarationNode is FnDecl fn) return ResolveTypeRef(fn.ReturnType);
        return GrobType.Unknown;
    }

    private GrobType SilentInferBinaryType(BinaryExpr bin) {
        if (IsComparisonOperator(bin.Operator)) return GrobType.Bool;
        if (bin.Operator is BinaryOperator.And or BinaryOperator.Or) return GrobType.Bool;

        GrobType left = SilentInferType(bin.Left);
        GrobType right = SilentInferType(bin.Right);

        if (left == GrobType.Unknown || right == GrobType.Unknown) return GrobType.Unknown;
        if (left == GrobType.Error || right == GrobType.Error) return GrobType.Error;
        if (left == GrobType.String && right == GrobType.String) return GrobType.String;
        if (BothNumeric(left, right)) {
            return (left == GrobType.Float || right == GrobType.Float) ? GrobType.Float : GrobType.Int;
        }
        return GrobType.Unknown;
    }

    private GrobType SilentInferUnaryType(UnaryExpr un) {
        GrobType operand = SilentInferType(un.Operand);
        return un.Operator switch {
            UnaryOperator.Negate when operand == GrobType.Int => GrobType.Int,
            UnaryOperator.Negate when operand == GrobType.Float => GrobType.Float,
            UnaryOperator.Not => GrobType.Bool,
            _ => GrobType.Unknown,
        };
    }

    private static GrobType SilentUnifyTypes(GrobType a, GrobType b) {
        if (a == b) return a;
        if (a == GrobType.Error || b == GrobType.Error) return GrobType.Error;
        if ((a == GrobType.Int && b == GrobType.Float) || (a == GrobType.Float && b == GrobType.Int))
            return GrobType.Float;
        return GrobType.Unknown;
    }

    private static SourceRange GetBindingRange(AstNode binding) => binding switch {
        ReadonlyDecl ro => ro.Range,
        VarDeclStmt vd => vd.Range,
        _ => new SourceRange(SourceLocation.Unknown, SourceLocation.Unknown),
    };
}
