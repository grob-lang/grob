using Grob.Compiler.Ast;
using Grob.Core;

namespace Grob.Compiler;

/// <summary>
/// An entry in the type checker's symbol table. Records the declared name,
/// resolved type, declaration site and the AST node that introduced the binding.
/// Set by the type checker; read by the compiler and (later) the LSP.
/// </summary>
public sealed class Symbol {
    /// <summary>The declared name exactly as it appears in source.</summary>
    public required string Name { get; init; }

    /// <summary>The resolved <see cref="GrobType"/> of this binding.</summary>
    public required GrobType Type { get; init; }

    /// <summary>
    /// The source location of the declaration statement or declaration node.
    /// Corresponds to the <c>DeclaredAt</c> field described in §3.1.1.
    /// </summary>
    public required SourceLocation DeclaredAt { get; init; }

    /// <summary>
    /// The AST node that introduced this binding — the <see cref="VarDeclStmt"/>,
    /// <see cref="FnDecl"/>, <see cref="ConstDecl"/>, <see cref="ReadonlyDecl"/>,
    /// or <see cref="TypeDecl"/> node. This is what <see cref="IdentifierExpr.Declaration"/>
    /// is set to for every identifier that resolves to this symbol.
    /// </summary>
    public required AstNode DeclarationNode { get; init; }

    /// <summary>
    /// <see langword="true"/> when this entry is a pass-1 forward-reference placeholder
    /// for a top-level value binding (D-321), registered before its initialiser type is
    /// known so a function body declared earlier can resolve it (D-166). Pass 2 re-registers
    /// the binding with its inferred type and clears this flag, so the same-scope
    /// redeclaration check (E1102) treats the pass-1 placeholder as not-yet-declared
    /// rather than a duplicate.
    /// </summary>
    public bool Provisional { get; init; }

    /// <summary>
    /// <see langword="true"/> when this entry is a parameter of a declared function. Such a
    /// symbol's <see cref="DeclarationNode"/> is the owning <see cref="FnDecl"/>, because a
    /// parameter has no node of its own, so this flag is what tells a call through the
    /// parameter apart from a call to the function itself.
    /// </summary>
    public bool IsParameter { get; init; }

    /// <summary>
    /// When <see cref="Type"/> is <see cref="GrobType.Function"/> or
    /// <see cref="GrobType.NullableFunction"/>, carries the structural descriptor
    /// (parameter types and return type). <see langword="null"/> for all other types
    /// and for <c>fn</c> declarations, whose return type is tracked separately in
    /// the type-checker's return-type stack (D-326). The checker replaces it, never edits
    /// the descriptor, when an assignment ends the binding's inferred return (D-461).
    /// </summary>
    public FunctionTypeDescriptor? FunctionDescriptor { get; internal set; }

    /// <summary>
    /// When <see cref="Type"/> is <see cref="GrobType.Struct"/> or
    /// <see cref="GrobType.NullableStruct"/>, carries the declared user type name so
    /// member access on this binding can resolve fields via the type registry
    /// (mirrors <see cref="FunctionDescriptor"/> for function types). Set for
    /// struct-typed parameters, whose declaration node is the owning <c>FnDecl</c>
    /// rather than the <c>Parameter</c> itself, so the name cannot be recovered from
    /// <see cref="DeclarationNode"/> alone. <see langword="null"/> for all other
    /// types and for <c>:=</c>-inferred struct bindings, which resolve their type
    /// name from the initialiser expression instead.
    /// </summary>
    public string? NamedStructTypeName { get; init; }

    /// <summary>
    /// When <see cref="Type"/> is <see cref="GrobType.Array"/> or <see cref="GrobType.NullableArray"/>,
    /// carries the array's element-type identity (D-351) — the array analogue of
    /// <see cref="NamedStructTypeName"/>/<see cref="FunctionDescriptor"/>, generalising the
    /// narrower struct-name-only, parameter-only channel Sprint 8 Increment E introduced for
    /// <c>formatAs</c>'s compile-time column derivation. Set for a <c>T[]</c>-annotated
    /// parameter (whose declaration node is the owning <c>FnDecl</c> rather than the
    /// <c>Parameter</c> itself, mirroring why <see cref="NamedStructTypeName"/> is threaded
    /// onto the symbol) and for a <c>:=</c>-inferred or explicitly annotated array local or
    /// field, whose element shape is resolved from the initialiser expression or the
    /// annotation itself. <see langword="null"/> when the element type could not be
    /// determined (an empty literal with no annotation stays permissive elsewhere). The
    /// checker replaces it, never edits the descriptor, when a store into an element ends
    /// the inferred return of a function element's shape (D-463).
    /// </summary>
    public ArrayTypeDescriptor? ArrayDescriptor { get; internal set; }

    /// <summary>
    /// When <see cref="Type"/> is <see cref="GrobType.Map"/>, carries the map's value-type
    /// identity (Sprint 9 Increment C0b-1) — the map analogue of <see cref="ArrayDescriptor"/>.
    /// v1 keys are <c>string</c>-only, so only the value channel is carried (no key channel).
    /// Set for a <c>map&lt;string, V&gt;</c>-annotated parameter (whose declaration node is
    /// the owning <c>FnDecl</c> rather than the <c>Parameter</c>, mirroring why
    /// <see cref="ArrayDescriptor"/> is threaded onto the symbol) and for a <c>:=</c>-inferred
    /// or explicitly annotated map local, whose value shape is resolved from the initialiser
    /// expression or the annotation itself. <see langword="null"/> when the value type could
    /// not be determined (a bare <c>map</c> annotation with no type arguments stays permissive
    /// elsewhere, mirroring the array analogue). Replaced as <see cref="ArrayDescriptor"/> is
    /// when a store into a value ends a function value's inferred return (D-463).
    /// </summary>
    public MapTypeDescriptor? MapDescriptor { get; internal set; }
}
