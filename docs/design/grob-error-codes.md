# Grob — Error Code Registry

> The authoritative registry for every error code emitted by the Grob compiler
> and runtime. This file is the source of truth; the website
> (`grob-lang.dev/errors`) is generated from it.
>
> **Stability:** see ADR-0017. Codes marked `pre-release` are subject to
> change until v1.0 ships; codes marked `stable` are immutable. A `pre-release`
> code that never shipped may be removed outright, and its number is permanently
> burned: never reused (D-410, applied to E4202 by D-425).
>
> _Created April 2026 — initial allocation, error-code numbering scheme session._
> _Authority: ADR-0014 (numbering scheme) and ADR-0017 (stability rule)._

---

## Format

Every code is an entry of the form `Exxxx`. The thousands digit encodes the
category; see ADR-0014 §Categories. Each entry in this registry has:

- `code` — the `Exxxx` identifier
- `title` — short title rendered after `error[Exxxx]:`
- `category` — one of: type / name resolution / syntax / module / param /
  runtime / internal
- `introduced` — Grob version in which the code first appeared
- `status` — `pre-release` / `stable` / `deprecated` / `retired`
- `description` — one-sentence description of the failure mode
- `throws_type` (runtime codes only) — the `GrobError` leaf this code
  corresponds to
- `superseded_by` (deprecated/retired only) — replacement code

Long-form documentation (cause / example / fix) lives in `docs/errors/Exxxx.md`,
read by `grob --explain Exxxx`.

---

## Category Map

| Range       | Category                       | Phase                   |
| ----------- | ------------------------------ | ----------------------- |
| E0001–E0999 | Type errors                    | Compile-time            |
| E1001–E1999 | Name resolution                | Compile-time            |
| E2001–E2999 | Syntax                         | Compile-time            |
| E3001–E3999 | Module / import                | Compile-time            |
| E4001–E4999 | Param / decorator              | Compile-time            |
| E5001–E5999 | Runtime                        | Runtime                 |
| E6001–E8999 | Reserved for future categories | —                       |
| E9001–E9999 | Internal compiler error        | Compile-time or runtime |

---

## Summary Index

| Code  | Title                                              | Category          | Status                |
| ----- | -------------------------------------------------- | ----------------- | --------------------- |
| E0001 | type mismatch                                      | Type              | pre-release           |
| E0002 | incompatible operands                              | Type              | pre-release           |
| E0003 | wrong number of arguments                          | Type              | pre-release           |
| E0004 | argument type mismatch                             | Type              | pre-release           |
| E0005 | return type mismatch                               | Type              | pre-release           |
| E0006 | undefined method on type                           | Type              | pre-release           |
| E0007 | invalid implicit conversion                        | Type              | pre-release           |
| E0008 | named argument before positional                   | Type              | pre-release           |
| E0009 | named argument names a required parameter           | Type              | pre-release           |
| E0010 | duplicate named argument                            | Type              | pre-release           |
| E0011 | unknown parameter name                              | Type              | pre-release           |
| E0012 | unknown field name                                  | Type              | pre-release           |
| E0013 | field default references sibling field              | Type              | pre-release           |
| E0014 | throw operand is not a GrobError subtype             | Type              | pre-release           |
| E0015 | catch type is not a GrobError subtype              | Type              | pre-release           |
| E0016 | duplicate key in map literal                       | Type              | pre-release           |
| E0017 | called value is not a function                     | Type              | pre-release           |
| E0018 | indexed value has no index                         | Type              | pre-release           |
| E0101 | nil dereference without `?.` or `??`               | Type              | pre-release           |
| E0102 | nullable interpolation                             | Type              | pre-release           |
| E0103 | non-nullable field requires initialiser            | Type              | pre-release           |
| E0104 | nullable type used where non-nullable required     | Type              | pre-release           |
| E0201 | reassignment of `const` binding                    | Type              | pre-release           |
| E0202 | reassignment of `readonly` binding                 | Type              | pre-release           |
| E0203 | reassignment of `param` binding                    | Type              | pre-release           |
| E0204 | mutation of `readonly` value                       | Type              | pre-release           |
| E0205 | non-constant expression in `const` right-hand side | Type              | pre-release           |
| E0206 | optional chaining `?.` in assignment target        | Type              | pre-release           |
| E0207 | constant expression cannot be evaluated            | Type              | pre-release           |
| E0301 | type cycle with no terminating field               | Type              | pre-release           |
| E0302 | recursive type without indirection                 | Type              | pre-release           |
| E0303 | circular type dependency among top-level value bindings | Type         | pre-release           |
| E0401 | generic type argument count mismatch               | Type              | pre-release           |
| E0402 | generic constraint violation                       | Type              | pre-release           |
| E0501 | `for...in` subject is not iterable                 | Type              | pre-release           |
| E0502 | single-identifier `for...in` over a `map`          | Type              | pre-release           |
| E0503 | descending range without explicit negative `step`  | Type              | pre-release           |
| E0504 | reassignment of `for...in` iterator variable       | Type              | pre-release           |
| E0505 | non-exhaustive switch expression                   | Type              | pre-release           |
| E0601 | invalid `guid` string literal                      | Type              | pre-release           |
| E0602 | invalid regex pattern                              | Type              | pre-release           |
| E1001 | undefined identifier                               | Name resolution   | pre-release           |
| E1002 | undefined member                                   | Name resolution   | pre-release           |
| E1003 | undefined module                                   | Name resolution   | pre-release           |
| E1004 | namespace used as a value                          | Name resolution   | pre-release           |
| E1101 | shadowed declaration                               | Name resolution   | pre-release (warning) |
| E1102 | name already declared in this scope                | Name resolution   | pre-release           |
| E1103 | reserved identifier used as a binding name         | Name resolution   | pre-release           |
| E1201 | forward reference inside function body             | Name resolution   | pre-release           |
| E1202 | use before declaration in block scope              | Name resolution   | pre-release           |
| E2001 | unexpected token                                   | Syntax            | pre-release           |
| E2002 | unterminated string literal                        | Syntax            | pre-release           |
| E2003 | unterminated block comment                         | Syntax            | pre-release           |
| E2004 | unterminated raw string                            | Syntax            | pre-release           |
| E2005 | invalid escape sequence                            | Syntax            | pre-release           |
| E2006 | invalid numeric literal                            | Syntax            | pre-release           |
| E2007 | invalid regex flag                                 | Syntax            | pre-release           |
| E2008 | unterminated regex literal                         | Syntax            | pre-release           |
| E2009 | unterminated string interpolation                  | Syntax            | pre-release           |
| E2010 | unexpected character                               | Syntax            | pre-release           |
| E2011 | stray semicolon                                    | Syntax            | pre-release           |
| E2012 | `#` not followed by `{`                            | Syntax            | pre-release           |
| E2013 | single-character operator requires doubling        | Syntax            | pre-release           |
| E2014 | unbalanced closing bracket                         | Syntax            | pre-release           |
| E2101 | bare `{` cannot begin an expression                | Syntax            | pre-release           |
| E2102 | empty type construction missing `{ }`              | Syntax            | pre-release           |
| E2201 | `import` after declaration                         | Syntax            | pre-release           |
| E2202 | `param` after `type`, `fn`, `const`, `readonly` or top-level statement | Syntax            | pre-release           |
| E2203 | top-level `return`                                 | Syntax            | pre-release           |
| E2204 | `try` without `catch` or `finally`                 | Syntax            | pre-release           |
| E2205 | `catch` after catch-all                            | Syntax            | pre-release           |
| E2206 | `finally` not last in `try`                        | Syntax            | pre-release           |
| E2207 | `return` / `break` / `continue` inside `finally`   | Syntax            | pre-release           |
| E2208 | duplicate field name in type declaration           | Syntax            | pre-release           |
| E2209 | trailing comma not permitted here                  | Syntax            | pre-release           |
| E2210 | line continuation rule violation                   | Syntax            | pre-release           |
| E2211 | `break` inside `select`                            | Syntax            | pre-release           |
| E2212 | `break` / `continue` outside a loop                | Syntax            | pre-release           |
| E2213 | duplicate `catch` for the same type                | Syntax            | pre-release           |
| E3001 | unknown plugin                                     | Module            | pre-release           |
| E3002 | plugin not installed                               | Module            | pre-release           |
| E3003 | circular import                                    | Module            | pre-release           |
| E3004 | invalid module alias                               | Module            | pre-release           |
| E3101 | ambiguous unqualified type reference               | Module            | pre-release           |
| E3102 | plugin type collides with stdlib type              | Module            | pre-release           |
| E3201 | manifest version mismatch                          | Module            | pre-release           |
| E4001 | unknown decorator                                  | Param / decorator | pre-release           |
| E4002 | decorator not permitted here                       | Param / decorator | pre-release           |
| E4101 | invalid `@allowed` argument                        | Param / decorator | pre-release           |
| E4102 | invalid `@minLength` / `@maxLength` / `@minValue` / `@maxValue` argument | Param / decorator | pre-release           |
| E4201 | `param` declaration syntax error                   | Param / decorator | pre-release           |
| E5001 | integer overflow                                   | Runtime           | pre-release           |
| E5002 | integer division by zero                           | Runtime           | pre-release           |
| E5003 | integer modulo by zero                             | Runtime           | pre-release           |
| E5004 | float division by zero                             | Runtime           | pre-release           |
| E5005 | float modulo by zero                               | Runtime           | pre-release           |
| E5006 | math domain violation                              | Runtime           | pre-release           |
| E5101 | array index out of range                           | Runtime           | pre-release           |
| E5102 | string bounds out of range                         | Runtime           | pre-release           |
| E5201 | nil dereference at runtime                         | Runtime           | pre-release           |
| E5301 | file not found                                     | Runtime           | pre-release           |
| E5302 | permission denied                                  | Runtime           | pre-release           |
| E5303 | path is a directory, file expected                 | Runtime           | pre-release           |
| E5304 | path is a file, directory expected                 | Runtime           | pre-release           |
| E5305 | I/O failure (residual)                             | Runtime           | pre-release           |
| E5401 | network connection failed                          | Runtime           | pre-release           |
| E5402 | HTTP error response                                | Runtime           | pre-release           |
| E5403 | DNS resolution failed                              | Runtime           | pre-release           |
| E5404 | network timeout                                    | Runtime           | pre-release           |
| E5501 | JSON parse error                                   | Runtime           | pre-release           |
| E5502 | JSON type coercion failure                         | Runtime           | pre-release           |
| E5601 | process timeout                                    | Runtime           | pre-release           |
| E5602 | process exit non-zero (under `OrFail`)             | Runtime           | pre-release           |
| E5603 | process spawn failed                               | Runtime           | pre-release           |
| E5701 | guid parse error                                   | Runtime           | pre-release           |
| E5702 | parse error (residual)                             | Runtime           | pre-release           |
| E5801 | required environment variable not set              | Runtime           | pre-release           |
| E5901 | call stack overflow                                | Runtime           | pre-release           |
| E5902 | circular initialisation                            | Runtime           | pre-release           |
| E5903 | runtime failure (residual catch-all)               | Runtime           | pre-release           |
| E5904 | unhandled exception reached the top level          | Runtime           | pre-release           |
| E5905 | result exceeds maximum size                        | Runtime           | pre-release           |
| E5906 | sort key type does not implement Comparable        | Runtime           | pre-release           |
| E9001 | internal compiler error — please report            | Internal          | pre-release           |

---

## Full Entries

### E0001 — type mismatch

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A value of one type was used where a different type was expected, with no implicit conversion available.
- **Source decision:** D-039; v1 Req §10 example.

---

### E0002 — incompatible operands

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A binary operator was applied to operand types it does not accept.
- **Source decision:** D-273; arithmetic and comparison operator type rules.

---

### E0003 — wrong number of arguments

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A function call supplied a number of arguments inconsistent with the function's parameters and any defaults.
- **Source decision:** D-031 (named parameters).

---

### E0004 — argument type mismatch

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A function call supplied an argument whose type does not match the corresponding parameter.

---

### E0005 — return type mismatch

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A `return` statement produced a value whose type does not match the function's declared return type.

---

### E0006 — undefined method on type

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A method was called on a value of a type that does not declare that method.
- **Source:** `grob-type-registry.md`.

---

### E0007 — invalid implicit conversion

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** An implicit conversion was attempted where Grob does not permit one. The only permitted implicit conversion is `int → float`.
- **Source decision:** D-178.

---

### E0008 — named argument before positional

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A named argument appeared before a positional argument at a call site. The calling convention requires all positional arguments first, then named arguments.
- **Source decision:** D-318 (D-113).

---

### E0009 — named argument names a required parameter

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A named argument named a required (defaultless) parameter. Only parameters with a default value may be passed by name; required parameters are positional-only.
- **Source decision:** D-318 (D-113).

---

### E0010 — duplicate named argument

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A parameter was supplied more than once — named twice, or named and also supplied positionally.
- **Source decision:** D-318 (D-113).

---

### E0011 — unknown parameter name

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A named argument named a parameter the callee does not declare.
- **Source decision:** D-318 (D-113).

---

### E0012 — unknown field name

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A construction site named a field that is not declared on the type being constructed. The construction analogue of E0011 (unknown parameter name). See §10 and D-330.
- **Source decision:** D-330.

---

### E0013 — field default references sibling field

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A field's default-value expression references another field of the same type by name. Field defaults evaluate at the construction site in the construction-site scope, where the sibling fields of the type are not in scope. See §10.
- **Source decision:** D-330.

---

### E0014 — throw operand is not a GrobError subtype

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** The operand of a `throw` statement did not resolve to `GrobError` or one of its ten leaves (D-284). `throw 42`, `throw "oops"` and throwing any other non-`GrobError` value are rejected here. Dedicated over folding into E0001 (general type mismatch) — the construction-site/throw-operand family already carries its own dedicated codes (E0011–E0013), per D-318/D-330's precedent of a distinct surface earning a distinct code.
- **Source:** `grob-language-fundamentals.md` §27; D-274; D-284.

---

### E0015 — catch type is not a GrobError subtype

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A typed `catch (<n>: <Type>)` clause named a type that is not `GrobError` or one of its ten leaves (D-284). `catch (e: int)` and similar are rejected here. Dedicated over folding into E0001 (general type mismatch), matching E0014's precedent for the throw-operand family — the catch-type surface is distinct and more actionable with its own code.
- **Source:** `grob-language-fundamentals.md` §27; D-274.

---

### E0016 — duplicate key in map literal

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A `map<K, V>{ ... }` literal listed the same string-literal key more than once. Mirrors E2208 (duplicate field name in a `type` declaration) and E0010 (duplicate named argument) in shape — a distinct construction-site surface earns its own code rather than folding into either, since neither is a map-literal entry.
- **Source decision:** D-376.

---

### E0017 — called value is not a function

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A call's callee has a known type that is not a function type: a parameter, binding, struct field or call result of type `int`, `string` or any other non-function type. Without this check the call would compile and fault in the VM. A callee of unknown type, such as an untyped lambda parameter, is not reported. A distinct failure from E0003 (wrong number of arguments), which assumes a function to count against, so it earns its own code (D-318 and D-330 are the precedents).
- **Source decision:** D-448.

---

### E0018 — indexed value has no index

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** An index, `receiver[index]`, has a receiver of a known type with no index: anything but an array or a map, among them `int`, `float`, `bool`, `string`, a function, a struct and a named type such as `guid` or `date`. Reported in every form of an index: a read, an assignment, a compound assignment and an increment. Without this check the index would compile and fault in the VM. A receiver of unknown type, such as an untyped lambda parameter, is not reported; a nullable array or map, or a receiver typed `nil`, is E0101. A string is read by position with `substring`, not indexed. The indexing counterpart of E0017, and dedicated for the same reason: E0001 compares a value against a type it is expected to have, and no type is expected of a receiver.
- **Source decision:** D-473.

---

### E0101 — nil dereference without `?.` or `??`

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A nullable value was dereferenced without optional chaining or nil coalescing, in a context where the type checker cannot prove the value is non-nil.
- **Source:** `grob-language-fundamentals.md` §21.

---

### E0102 — nullable interpolation

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A nullable value was used inside a string interpolation expression. Resolve with `??` or with a narrowing `if`.
- **Source decision:** D-279.

---

### E0103 — non-nullable field requires initialiser

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A type construction omitted a non-nullable field that has no default value.

---

### E0104 — nullable type used where non-nullable required

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A value of type `T?` was assigned to a binding, parameter, or field of type `T`.

---

### E0201 — reassignment of `const` binding

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A `const` binding cannot be reassigned. Use `readonly` for runtime-once bindings or `:=` for mutable bindings.
- **Source decision:** D-288; D-292.

---

### E0202 — reassignment of `readonly` binding

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A `readonly` binding cannot be reassigned after its initialiser has run. Use `:=` for mutable bindings.
- **Source decision:** D-288; D-291.

---

### E0203 — reassignment of `param` binding

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A `param` binding is implicitly `readonly` and cannot be reassigned. Copy to a local variable to mutate.
- **Source decision:** D-291 (param implicitly readonly).

---

### E0204 — mutation of `readonly` value

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A `readonly` value cannot be mutated. This includes mutating fields of a `readonly` struct or appending to a `readonly` array. A named type's properties (D-356) are read-only on every binding, so `d.year = 2020` on a `date` is E0204 by assignment, compound assignment or `++`/`--` (D-440). So are the properties of the built-in types: `length` and `isEmpty` of an array and of a string, and `length`, `isEmpty`, `keys` and `values` of a map (D-469).
- **Source decision:** D-291 (deep immutability); D-440 (named-type properties); D-469 (built-in type properties).

---

### E0205 — non-constant expression in `const` right-hand side

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** The right-hand side of a `const` declaration must be a compile-time constant expression (D-289). Allowed forms are: literals, grouped literals, binary arithmetic/comparison/logical operators on constant operands, unary `-`/`!` on constant operands, and references to other `const`-bound identifiers. References to `readonly` or mutable identifiers, function calls, array/map literals, and interpolated strings with `${}` are not allowed. Change the binding to `readonly` if a runtime value is needed.
- **Source decision:** D-288; D-289.

---

### E0206 — optional chaining `?.` in assignment target

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** The optional-chaining operator `?.` cannot appear in the target position of an assignment (`a?.b = v`). An optional chain may produce `nil` when the receiver is nil, making the assignment semantically undefined. Use `.` (non-optional access) for assignment targets, or restructure the code to guard the nil case before assigning.
- **Source decision:** Sprint 6 Increment C (struct field assignment).

---

### E0207 — constant expression cannot be evaluated

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A `const`'s value is folded at compile time (D-293), and folding it fails with a fault the same operation raises at run time: an `int` result outside the 64-bit range (E5001 at run time), an `int` divided or taken modulo by zero (E5002, E5003) or a `float` divided or taken modulo by `0.0` or `-0.0` (E5004, E5005; D-273). Reported at the operation that fails, as in `const x := 1 / 0` or `const m := -9223372036854775807 - 1` then `const y := -m`. A `const` that reads one which failed reports nothing more. Dedicated rather than reusing the runtime codes, which ADR-0014's category scheme keeps out of compile-time diagnostics (as E0601's entry records), and rather than folded into E0205, which refuses an expression that is not of constant form: `1 / 0` is of constant form.
- **Source decision:** D-473.

---

### E0301 — type cycle with no terminating field

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A type declaration contains a cycle of required non-nullable fields that would produce an infinitely-sized value. Break the cycle with a nullable field, an array, or a map.
- **Source decision:** D-287. Replaces the placeholder `E—cycle`.

---

### E0302 — recursive type without indirection

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A type's required field references the type itself directly. Sibling of E0301 — fires on the trivial single-type self-reference case where E0301's multi-step cycle walk is not needed.
- **Source decision:** D-287.

---

### E0303 — circular type dependency among top-level value bindings

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** Two or more unannotated top-level value bindings (`readonly` or `:=`) form a cycle in their initialisers such that the type of each binding cannot be resolved without first knowing the type of another in the cycle. Annotated bindings are resolved from their declared type and do not participate in value-type dependency edges; annotated mutual cycles surface instead as runtime E5902.
- **Source decision:** D-323.

---

### E0401 — generic type argument count mismatch

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A generic call site supplied a number of type arguments inconsistent with the generic's declaration.
- **Source decision:** D-286 (generic type argument forward references); OQ-001.

---

### E0402 — generic constraint violation

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A generic type argument does not satisfy the constraint declared on the type parameter of the native being called. Constraints are declared per-signature by the native that owns the parameter, never written in Grob source (D-418) — v1 has no declaration-site constraint syntax. Example: `csv.Table.mapAs<T>()` constrains `T` to an array of named struct types, so `table.mapAs<Employee>()` is E0402 and `table.mapAs<Employee[]>()` is correct.
- **Source decision:** D-281.

---

### E0501 — `for...in` subject is not iterable

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** The subject of a `for...in` loop is not an array, a map or a numeric range. Only those three forms can be iterated.
- **Source decision:** Sprint 4 Increment C.

---

### E0502 — single-identifier `for...in` over a `map`

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A `for...in` loop over a `map` must bind two identifiers (`for k, v in m`). Iterate the keys alone with `for k in m.keys`.
- **Source decision:** Sprint 4 Increment C.

---

### E0503 — descending range without explicit negative `step`

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A numeric range whose start bound is greater than its end bound descends, and a descending range requires an explicit negative `step`. Add `step -1` (or another negative step) to iterate downward.
- **Source decision:** Sprint 4 Increment C.

---

### E0504 — reassignment of `for...in` iterator variable

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** The iteration variable of a `for...in` loop (`item`, the index `i`, or the map `k`/`v`) is immutable within the loop body and cannot be reassigned. Copy it to a `:=` binding to mutate a local.
- **Source decision:** Sprint 4 Increment C.

---

### E0505 — non-exhaustive switch expression

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A switch expression must cover every possible value of its scrutinee (§3.1). Coverage is proven by a `_` catch-all arm, by matching both `true` and `false` for a `bool` scrutinee, or by matching `nil` and otherwise covering the element type for a nullable scrutinee. Relational patterns never contribute to exhaustiveness. Add a `_` arm or cover the remaining cases. This is the deliberate counterpart to the non-exhaustive `select` statement (D-301).
- **Source decision:** Sprint 4 Increment E.

---

### E0601 — invalid `guid` string literal

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** `guid.parse(s)` with a **string-literal** argument is validated at compile time: a malformed literal (not a parseable GUID) is a compile error, not a runtime `ParseError`. `guid.parse(someVariable)` (a non-literal argument) is unaffected and stays a runtime `E5701` path. Dedicated rather than folded into `E5701` — that code is `Runtime` category and ADR-0014's category scheme forbids reusing a runtime code for a compile-time diagnostic.
- **Source decision:** D-149 (Sprint 8 Increment D).

---

### E0602 — invalid regex pattern

- **Category:** Type
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A pattern known at compile time is validated with .NET's parser under the options it will run with. It fires on a regex literal's body, on a string-literal pattern argument to `regex.compile` or to a `regex` module function, and on `@pattern`'s argument. The message gives the error kind; the caret sits where .NET stopped parsing when the literal's text maps one-to-one onto the pattern (a regex literal, a single-line backtick string, a double-quoted string with no escape before that point) and at the opening delimiter otherwise. A double-quoted pattern is validated after its escapes are decoded, so it is checked as it will run. A pattern built at run time is not checked here; `regex.compile` throws `ParseError` (`E5702`) instead. Sits beside E0601, the same shape.
- **Source decision:** D-432 Decision 5 (specified); D-440 (minted).

---

### E1001 — undefined identifier

- **Category:** Name resolution
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A bare identifier was referenced and is not declared in any enclosing scope.

---

### E1002 — undefined member

- **Category:** Name resolution
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A member access (`obj.field`) referenced a field or method not declared on the value's type.

---

### E1003 — undefined module

- **Category:** Name resolution
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A module-qualified call (`module.fn`) referenced a function not declared on the imported module. Also covers an unknown member on a core-module namespace (e.g. `math.nope()`, `math.nope`) — the namespace resolves, but it has no such member (D-342).

---

### E1004 — namespace used as a value

- **Category:** Name resolution
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A core-module namespace (e.g. `math`) was referenced in value position — bound to a variable (`x := math`), passed as an argument (`print(math)`), or otherwise used where a value is expected. A namespace is a compile-time name category, not a runtime value; only `namespace.member` member access is legal. Rename the binding target or remove the bare reference.
- **Source decision:** D-342.

---

### E1101 — shadowed declaration

- **Category:** Name resolution
- **Introduced:** v1
- **Status:** pre-release (severity: warning)
- **Description:** A local declaration shadows a name from an enclosing scope. Emitted as a warning per D-024; reserved as `Exxxx` because the diagnostic-emission machinery is shared with errors and a future `--strict` mode may promote it.
- **Source decision:** D-024. Flagged for the warnings allocation pass.

---

### E1102 — name already declared in this scope

- **Category:** Name resolution
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A binding-introducing form (`:=`, `readonly`, `const`, `fn`, `type`, `param`) declared a name that is already bound in the same scope. The diagnostic is emitted at the second (offending) declaration. For `:=` use `=` to reassign an existing variable binding. For `fn`/`type`/`readonly`/`const`/`param` rename the declaration. A `param` carries the diagnostic only when it collides with another `param`; in a cross-kind collision §19's ordering rule makes the `param` the earlier declaration, so the diagnostic lands on the other form (D-412).
- **Source decision:** Sprint 3 Increment A; broadened to all top-level binding forms by D-324; extended to `param` declarations by D-412.

---

### E1103 — reserved identifier used as a binding name

- **Category:** Name resolution
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A reserved identifier was used as a binding name — a field, parameter, local or function. Reserved identifiers lex as ordinary identifiers and stay legal as member names after a `.`, but they may not be bound by user code. The v1 reserved identifiers are `formatAs` (D-282) and `select` (D-320). Rename the binding. This is what lets the `select` statement and the `arr.select(fn)` pipeline transform (D-280) share the name, and what lets `formatAs` be a module accessor without occupying the binding namespace.
- **Source decision:** D-320 (rule generalised from D-282; the `formatAs` reserved-identifier rule shipped without a code and is now covered here).

---

### E1201 — forward reference inside function body

- **Category:** Name resolution
- **Introduced:** v1
- **Status:** pre-release
- **Description:** Inside a function body, a local variable was referenced before its declaration in the same scope. Forward references are permitted at the top level (D-286) but not within function bodies.
- **Source decision:** D-166; D-286.

---

### E1202 — use before declaration in block scope

- **Category:** Name resolution
- **Introduced:** v1
- **Status:** pre-release
- **Description:** Inside a nested block, a local variable was referenced before its declaration in that block. Sibling of E1201 with tighter scope context.

---

### E2001 — unexpected token

- **Category:** Syntax
- **Introduced:** v1
- **Status:** pre-release
- **Description:** The parser encountered a token that does not fit the surrounding grammatical context.

---

### E2002 — unterminated string literal

- **Category:** Syntax
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A double-quoted string literal was opened and never closed before end of file or end of line.

---

### E2003 — unterminated block comment

- **Category:** Syntax
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A `/* */` block comment was opened and never closed before end of file.

---

### E2004 — unterminated raw string

- **Category:** Syntax
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A backtick-delimited raw string was opened and never closed before end of file.
- **Source decision:** D-285.

---

### E2005 — invalid escape sequence

- **Category:** Syntax
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A backslash escape sequence in a double-quoted string is not one of the defined forms. Unknown escapes are a compile error, not a permissive pass-through.
- **Source:** `grob-language-fundamentals.md` §8.

---

### E2006 — invalid numeric literal

- **Category:** Syntax
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A numeric literal is malformed — bad hex digits, misplaced underscores, invalid binary digits, or an overflowing literal.
- **Source:** `grob-language-fundamentals.md` §8.

---

### E2007 — invalid regex flag

- **Category:** Syntax
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A character following the closing `/` of a regex literal is not one of the supported flags (`i`, `m`). A flag other engines use carries a hint: `g` points at `matchAll` and `replaceAll`, and `s` and `x` at the inline `(?s)` and `(?x)`.
- **Source decision:** D-089; D-432 Decision 3 (the hints, implemented by D-440).

---

### E2008 — unterminated regex literal

- **Category:** Syntax
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A regex literal opened with `/` was not closed before end-of-line or end-of-file.

---

### E2009 — unterminated string interpolation

- **Category:** Syntax
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A `${` interpolation opener inside a string literal was never closed before end-of-file.

---

### E2010 — unexpected character

- **Category:** Syntax
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A character was encountered that is not valid in any token position.

---

### E2011 — stray semicolon

- **Category:** Syntax
- **Introduced:** v1
- **Status:** pre-release
- **Description:** Semicolons are not used in Grob — newlines terminate statements.

---

### E2012 — `#` not followed by `{`

- **Category:** Syntax
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A lone `#` is not a Grob token. `#{ }` opens an anonymous-struct literal.

---

### E2013 — single-character operator requires doubling

- **Category:** Syntax
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A bare `&` or `|` is not a Grob operator; use `&&` or `||`.

---

### E2014 — unbalanced closing bracket

- **Category:** Syntax
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A `)`, `]`, or `}` was encountered with no matching opener.

---

### E2101 — bare `{` cannot begin an expression

- **Category:** Syntax
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A bare `{` always begins a block. Use `#{ }` for an anonymous struct literal or `TypeName { }` for a named type construction.
- **Source decision:** D-043.

---

### E2102 — empty type construction missing `{ }`

- **Category:** Syntax
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A named type construction was written without the required `{ }` body, even when the type has only defaultable fields.

---

### E2201 — `import` after declaration

- **Category:** Syntax
- **Introduced:** v1
- **Status:** pre-release
- **Description:** `import` statements must precede all other declarations and code.
- **Source:** `grob-language-fundamentals.md` §19.

---

### E2202 — `param` after `type`, `fn`, `const`, `readonly` or top-level statement

- **Category:** Syntax
- **Introduced:** v1
- **Status:** pre-release
- **Description:** `param` declarations must precede `type` declarations, function declarations, `const` and `readonly` declarations and top-level code (D-412 places `const`/`readonly` in the top-level-code category). Where a misplaced `param` also collides with an existing top-level name, only this ordering error is reported; the E1102 collision is suppressed as a cascade (D-412).
- **Source:** `grob-language-fundamentals.md` §19; D-412; D-424 (first throw site, and the retitle from "`param` after `fn` or top-level statement").

---

### E2203 — top-level `return`

- **Category:** Syntax
- **Introduced:** v1
- **Status:** pre-release
- **Description:** `return` is not valid at script level. Use `exit(<n>)` to terminate a script with a status code.
- **Source:** `grob-language-fundamentals.md` §22.

---

### E2204 — `try` without `catch` or `finally`

- **Category:** Syntax
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A `try` block must be followed by at least one `catch` clause or a `finally` block.
- **Source decision:** D-274; D-275.

---

### E2205 — `catch` after catch-all

- **Category:** Syntax
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A bare `catch e` (catch-all) must be the last catch clause. Any catch after the catch-all is unreachable.
- **Source decision:** D-274.

---

### E2206 — `finally` not last in `try`

- **Category:** Syntax
- **Introduced:** v1
- **Status:** pre-release
- **Description:** `finally`, when present, must appear after all `catch` clauses and may appear at most once.
- **Source decision:** D-275.

---

### E2207 — `return` / `break` / `continue` inside `finally`

- **Category:** Syntax
- **Introduced:** v1
- **Status:** pre-release
- **Description:** Control-flow exits are not permitted inside a `finally` block. This is a deliberate divergence from C# — the "finally overrides return" behaviour has no legitimate use case.
- **Source decision:** D-275.

---

### E2208 — duplicate field name in type declaration

- **Category:** Syntax
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A `type` declaration listed the same field name more than once.

---

### E2209 — trailing comma not permitted here

- **Category:** Syntax
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A trailing comma is permitted in every comma-separated **list** in the language (`grob-language-fundamentals.md` §16, D-165/D-421) — there are no list constructs that reject one. This code covers the two comma positions that are not lists: a grouping parenthesis carrying a stray comma (`(x,)` — Grob has no tuples, so `( expr )` is always a grouping and a comma inside it terminates nothing), and an argument list whose only content is a comma (`foo(,)`). A **leading** or **doubled** comma (`[, 1]`, `foo(1,, 2)`) is a different mistake and raises E2001 at the position where an element was expected, not this code.

---

### E2210 — line continuation rule violation

- **Category:** Syntax
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A statement spans multiple lines in a way the implicit line-continuation heuristic cannot resolve. Add explicit grouping or restructure.
- **Source:** `grob-language-fundamentals.md` §14.

---

### E2211 — `break` inside `select`

- **Category:** Syntax
- **Introduced:** v1
- **Status:** pre-release
- **Description:** `break` does not apply inside a `select` arm. `select` has no fall-through (D-301), so there is nothing for `break` to exit, and `break` is not retargeted at an enclosing loop. Fires at any nesting, whether or not a loop encloses the `select`. To exit an enclosing loop from inside a `select`, restructure into a function and use `return`, or use a flag variable. `continue` inside a `select` is permitted and applies to the nearest enclosing loop.
- **Source decision:** D-315.
- **Source:** `grob-language-fundamentals.md` §3.

---

### E2212 — `break` / `continue` outside a loop

- **Category:** Syntax
- **Introduced:** v1
- **Status:** pre-release
- **Description:** `break` and `continue` are only valid inside a loop body (`while`, `for...in`). Neither appears inside any enclosing loop at the point of use. A `continue` inside a `select` resolves to the nearest enclosing loop and only raises this error when no loop encloses the `select`; a `break` inside a `select` raises E2211 instead.
- **Source decision:** D-315.
- **Source:** `grob-v1-requirements.md` §4.

---

### E2213 — duplicate `catch` for the same type

- **Category:** Syntax
- **Introduced:** v1
- **Status:** pre-release
- **Description:** Two typed `catch (<n>: <Type>)` clauses on the same `try` name the same exception type. Dedicated over folding into E2205 (`catch` after catch-all, D-083) — "catch for `IoError` already declared" is a distinct and more actionable diagnostic than the catch-all-ordering failure, per the `allocating-an-error-code` fold-vs-new precedent.
- **Source:** `grob-language-fundamentals.md` §27; D-274.

---

### E3001 — unknown plugin

- **Category:** Module
- **Introduced:** v1
- **Status:** pre-release
- **Description:** An `import` referenced a plugin name that does not match any known package.
- **Source decision:** D-026; D-032.

---

### E3002 — plugin not installed

- **Category:** Module
- **Introduced:** v1
- **Status:** pre-release
- **Description:** An `import` referenced a known plugin that has not been installed via `grob install`. Plugins never auto-download at runtime.
- **Source decision:** D-026.

---

### E3003 — circular import

- **Category:** Module
- **Introduced:** v1
- **Status:** pre-release
- **Description:** Two or more modules import each other, directly or transitively. Circular imports are an explicit non-feature.
- **Source:** `grob-language-fundamentals.md` §23.

---

### E3004 — invalid module alias

- **Category:** Module
- **Introduced:** v1
- **Status:** pre-release
- **Description:** An `import X as <alias>` uses an alias that is reserved, conflicts with a keyword, or is otherwise not a valid identifier.

---

### E3101 — ambiguous unqualified type reference

- **Category:** Module
- **Introduced:** v1
- **Status:** pre-release
- **Description:** Two imported plugins each register a type with the same unqualified name. Add `as <alias>` to one of the imports to disambiguate.
- **Source:** Session D Part 1, §D3 plugin type registration.

---

### E3102 — plugin type collides with stdlib type

- **Category:** Module
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A plugin registers a type whose unqualified name shadows a stdlib type. Add `as <alias>` to the plugin import.
- **Source:** Session D Part 1, §D3.

---

### E3201 — manifest version mismatch

- **Category:** Module
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A `grob.json` version constraint is not satisfied by the installed version of a plugin.
- **Source:** install strategy; `grob-install-strategy.md`.

---

### E4001 — unknown decorator

- **Category:** Param / decorator
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A decorator was applied that is not one of the recognised decorators. The v1 set is fixed at seven by D-411: `@secure`, `@allowed`, `@minLength`, `@maxLength`, `@minValue`, `@maxValue`, `@pattern`. `@pattern` is specified but not yet built — it lands with the `regex` increment, which supplies the compiled-pattern value it validates against.
- **Source decision:** D-072; D-411 (the seven-decorator set); D-424 (first throw site; `@pattern` is recognised rather than unknown, so it is never E4001).

---

### E4002 — decorator not permitted here

- **Category:** Param / decorator
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A decorator was applied where it is not valid. Four distinct conditions share this code, each with its own message (D-424): (1) a decorator outside a `param` declaration — decorators are a `param`-only construct (§19), so one in a function parameter list is rejected here; (2) a decorator applied to a param whose declared type it does not support, such as `@secure` or `@pattern` on a non-`string`; (3) the same decorator applied twice to one `param`; (4) a wrong argument count on `@secure`, which takes none, or `@pattern`, which takes one string literal. The last of those sits here because §19's table assigns E4101 to `@allowed` and E4102 to the four length and value constraints, leaving `@secure` and `@pattern` without a code of their own, and D-424 mints none.
- **Source decision:** D-072; D-424 (first throw sites, and the `param`-only rule).

---

### E4101 — invalid `@allowed` argument

- **Category:** Param / decorator
- **Introduced:** v1
- **Status:** pre-release
- **Description:** `@allowed(...)` received an argument list that is not a homogeneous set of literals matching the param's type. This is a grammar-level rejection at compile time, distinct from runtime validation failures, which fall under the runtime category.
- **Source decision:** D-186 (validation decorators were a scope-cut candidate, removed by D-411; D-433 retired the list); D-424 (first throw site). Arity, non-literal arguments, heterogeneous values and a value not assignable to the param's declared type all report here, each at the offending argument's own position.

---

### E4102 — invalid `@minLength` / `@maxLength` / `@minValue` / `@maxValue` argument

- **Category:** Param / decorator
- **Introduced:** v1
- **Status:** pre-release
- **Description:** One of the four length and value constraints received a bad argument, or was applied to a param whose declared type does not support it. `@minLength(n)` and `@maxLength(n)` take one non-negative integer literal and apply to a `string` or an array; `@minValue(n)` and `@maxValue(n)` take one numeric literal and apply to an `int` or a `float`. The four share one validation shape and differ only in the argument's type, which is why D-424 widened this code rather than minting a sibling — a code per decorator pair scales badly against a seven-decorator set and would leave `@pattern` wanting an eighth of its own.
- **Source:** `grob-language-fundamentals.md` §19 (Decorators); D-186; D-411 (the seven-decorator set); D-424 (first throw site, and the retitle that widened this code to all four).

---

### E4201 — `param` declaration syntax error

- **Category:** Param / decorator
- **Introduced:** v1
- **Status:** pre-release
- **Description:** A `param` declaration is malformed — a missing type annotation (the annotation is mandatory; parameters are never inferred), a default introduced with `:=` instead of `=`, a decorator line not followed by a `param` declaration, or a decorator not followed by a newline (§19's production is `{ decorator newline } "param" ...`: a decorator sits on its own line above the declaration it modifies). Decorators are a `param`-only construct (D-424), so there is no second, inline form to distinguish this from. Per D-410 a parameter is one `param` line with no enclosing block; `param {` is not a Grob form.
- **Source:** `grob-language-fundamentals.md` §19, "The `param` declaration"; D-410; D-415 (first throw site, and the retitle from "`param` block syntax error").

---

### E5001 — integer overflow

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `ArithmeticError`
- **Description:** An `int` arithmetic operation produced a value outside the 64-bit signed range. Grob uses checked arithmetic — overflow is never silent.
- **Source:** `grob-language-fundamentals.md` §15; D-167.

---

### E5002 — integer division by zero

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `ArithmeticError`
- **Description:** `int / 0` is a runtime error. No form of integer division by zero is silent.
- **Source decision:** D-278.

---

### E5003 — integer modulo by zero

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `ArithmeticError`
- **Description:** `int % 0` is a runtime error.
- **Source:** `grob-language-fundamentals.md` §15.

---

### E5004 — float division by zero

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `ArithmeticError`
- **Description:** `x / 0.0` is a runtime error. Grob does not propagate `±Infinity` from a literal zero divisor.
- **Source decision:** D-273.

---

### E5005 — float modulo by zero

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `ArithmeticError`
- **Description:** `x % 0.0` is a runtime error. Consistent with E5004.
- **Source decision:** D-273.

---

### E5006 — math domain violation

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `ArithmeticError`
- **Description:** `math.sqrt(negative)`, `math.log(0)`, `math.log(negative)` and similar domain violations throw rather than silently producing `NaN`.
- **Source decision:** D-284; Session D Part 1 stdlib gap-fill.

---

### E5101 — array index out of range

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `IndexError`
- **Description:** An array index was negative or greater than or equal to the array's length.
- **Source decision:** D-284.

---

### E5102 — string bounds out of range

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `IndexError`
- **Description:** A string-bounds argument was outside the source string's length —
  either a `substring` `start`/`length` pair describing a range past the string's end,
  or a `left`/`right` character count exceeding the string's actual length.
- **Throw sites:** `string.substring`, `string.left`, `string.right`.
- **Source decision:** D-284 (leaf), D-407 (throw sites; distinguished from `E5101`'s
  array-index domain).

---

### E5201 — nil dereference at runtime

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `NilError`
- **Description:** A nullable value was dereferenced at runtime where the type checker permitted the access (e.g. through a cast or a runtime-typed value). Runtime sibling of E0101.
- **Source decision:** D-284.

---

### E5301 — file not found

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `IoError`
- **Description:** A file system operation referenced a path that does not exist.

---

### E5302 — permission denied

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `IoError`
- **Description:** A file system operation was rejected by the operating system due to insufficient permissions.

---

### E5303 — path is a directory, file expected

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `IoError`
- **Description:** A file-shaped operation (e.g. `fs.readText()`) was applied to a directory path.

---

### E5304 — path is a file, directory expected

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `IoError`
- **Description:** A directory-shaped operation (e.g. `fs.list()`) was applied to a file path.

---

### E5305 — I/O failure (residual)

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `IoError`
- **Description:** An I/O operation failed for a reason that does not fit the more specific I/O codes. The bar for emitting this stays high — specific failures get specific codes.

---

### E5401 — network connection failed

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `NetworkError`
- **Description:** An HTTP or other network request failed to establish a connection.

---

### E5402 — HTTP error response

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `NetworkError`
- **Description:** An HTTP request returned a non-2xx status code under a call site that surfaces this as an exception. The `statusCode` field on `NetworkError` carries the code.
- **Source decision:** D-284 (`NetworkError` adds `statusCode: int?`).

---

### E5403 — DNS resolution failed

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `NetworkError`
- **Description:** A network request could not resolve the supplied host name.

---

### E5404 — network timeout

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `NetworkError`
- **Description:** A network request exceeded its configured timeout before completing.

---

### E5501 — JSON parse error

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `JsonError`
- **Description:** `json.parse()` was called on input that is not well-formed JSON.
- **Source decision:** D-284.

---

### E5502 — JSON type coercion failure

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `JsonError`
- **Description:** A `json.Node` access or `mapAs<T>()` runtime coercion encountered a value whose JSON shape does not match the target type.
- **Source decision:** D-284.

---

### E5601 — process timeout

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `ProcessError`
- **Description:** A subprocess exceeded its configured `timeout` parameter and was terminated.
- **Source decision:** D-147.

---

### E5602 — process exit non-zero (under `OrFail`)

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `ProcessError`
- **Description:** `process.runOrFail()` or `process.runShellOrFail()` observed a non-zero exit code from the subprocess.

---

### E5603 — process spawn failed

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `ProcessError`
- **Description:** A subprocess could not be started — typically because the executable was not found on `PATH` or the path supplied does not exist.

---

### E5701 — guid parse error

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `ParseError`
- **Description:** `guid.parse()` was called on a string that is not a valid GUID representation.
- **Source decision:** D-284 message template.

---

### E5702 — parse error (residual)

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `ParseError`
- **Description:** Reserved for future explicit parse operations (`int.parse`, `float.parse`, `date.parse`) which throw `ParseError` per D-284.
- **Throw sites:** `date.parse`, `date.toZone` (a zone the host does not know, D-459) and the `regex` module's pattern, flag and timeout checks.

---

### E5801 — required environment variable not set

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `LookupError`
- **Description:** `env.require()` was called for an environment variable that is not set.
- **Source decision:** D-284 message template; D-074.

---

### E5901 — call stack overflow

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `RuntimeError`
- **Description:** Recursive call depth exceeded the VM's call frame limit.
- **Source decision:** D-284 (`RuntimeError` shrunk to VM-level residual).

---

### E5902 — circular initialisation

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `RuntimeError`
- **Description:** A top-level binding's initialiser called a function that read another top-level binding before that binding's declaration had executed. Detected via the three-state initialisation tag.
- **Source decision:** D-294. Replaces an unassigned placeholder.

---

### E5903 — runtime failure (residual catch-all)

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `RuntimeError`
- **Description:** A runtime failure that does not fit any more specific category. The bar for emitting this stays high — specific failures get specific codes.
- **Throw sites:** `string.replace` with an empty search text and `guid.newV5` with a namespace that is not a `guid` (D-459), and the `regex` module's matching timeout and a replacement function that returns no string; the value stack's overflow is raised with it too.

---

### E5904 — unhandled exception reached the top level

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** the thrown value's own type (always a `GrobError` subtype) — this code re-raises rather than detects one specific failure domain, so it carries no single fixed leaf the way every other Runtime code does.
- **Description:** A user-authored `throw` propagated past every call frame with no `catch` in the chain to handle it (Sprint 7 Increment A — no handler table exists yet; Increment B adds `try`/`catch`). The VM unwinds every frame, closing upvalues by location (D-325), and raises this code carrying the thrown exception's type name and `message` field. Distinct from the existing E53xx–E59xx codes, each of which is scoped to one specific detected VM-level failure (file not found, stack overflow, …) — none of those fit "a user-authored throw reached the top level", so a dedicated code was registered rather than folding into an ill-fitting one. When a `finally`'s `throw` replaced the error in flight (D-275), this code names the replacement and is located where the replaced error was raised, whether that was a `throw` (D-458) or a fault the VM or a native raised, whose own code it then takes the place of (D-462).
- **Source:** `grob-language-fundamentals.md` §27 (unhandled-exception behaviour); D-322 (`file:line` runtime diagnostic shape).

---

### E5905 — result exceeds maximum size

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `RuntimeError`
- **Description:** A native operation's result would exceed the allocation ceiling the native-throw seam enforces on user-supplied count/width/size arguments (`string.repeat`, `string.padLeft`, `string.padRight`) — a size limit, not an array or substring bounds violation.
- **Source decision:** D-382. Correctness batch — repoints the two D-366 allocation-ceiling throws — `RejectOversizedWidth` (guarding `padLeft`/`padRight`) and `RejectOversizedRepeat` (guarding `repeat`) — which previously (and wrongly) reused `E5101`.

---

### E5906 — sort key type does not implement Comparable

- **Category:** Runtime
- **Introduced:** v1
- **Status:** pre-release
- **Throws:** `RuntimeError`
- **Description:** Array `sort`'s key comparator was given a key type that does not implement `Comparable` — a kind mismatch between two keys, a kind with no ordering (`array`, `map`) or a `Struct` pairing that is not `date`/`date` or `guid`/`guid`.
- **Source decision:** D-382. Correctness batch — repoints `GrobValueComparer`'s three throw sites, which previously (and wrongly) reused the compile-time `E0004`, and routes the fault through the native-throw seam so it is catchable from Grob source.

---

### E9001 — internal compiler error — please report

- **Category:** Internal
- **Introduced:** v1
- **Status:** pre-release
- **Description:** The compiler reached a state it does not know how to recover from. This is a bug in Grob, not in the user's script. Diagnostic includes a request to file an issue with the offending source.

---

## Retired Codes

None as of v1.

---

## Deprecated Codes

None as of v1.

---

**Total: 124 codes across 7 categories.** This is the canonical current count;
it is the live total in the summary index above and is asserted equal to
`ErrorCatalog.All.Count` by the consistency drift gate (`Grob.Consistency.Tests`,
D-316). The dated lines below are the historical record of how the count
changed; this line is the single source for the present total.

_Updated November 2026 — D-448 added one code: E0017 (called value is not a function), the next free entry in the E00xx sub-block of the Type category, bringing the total from 121 to 122. A callee of known non-function type, such as an `int` parameter, compiled and then faulted in the VM; it is now rejected at compile time. A callee of unknown type, such as an untyped lambda parameter, is still not checked. No existing code fits: E0003 counts arguments against a function and E1002 is a missing member, not a present one of the wrong type._

_Updated November 2026 — D-433. E4101's source note no longer calls validation decorators a_
_scope-cut candidate, and its description drops the clause conditioning runtime validation on_
_the cut: D-411 removed decorators from the list and D-433 retired it. No code changes._

_Updated September 2026 — D-424, R-01. **E4202 removed; 121 -> 120.** Its condition_
_-- a `param` declaration after the parameter group has closed -- is a strict subset_
_of E2202's, which D-424 gave its first throw site in the same increment, so the two_
_codes could not both survive ordering enforcement. The removal was deferred from_
_D-410 to here for a technical reason D-414 recorded: removing E4202 before E2202_
_had a throw site would have left the ordering condition with no code at all._
_**E4202's number is permanently burned and is never reused**, per D-410's_
_clarification of ADR-0017 for the never-shipped pre-release case. The_
_`ErrorCatalog.cs` deletion, this registry edit and the count anchor in_
_`ErrorCodeCountTests` are one commit, which is what keeps the D-316 agreement gate_
_green. `docs/errors/examples/param-after-param-block-ends/` is removed with it -- a_
_worked example for a code that no longer exists._

_Updated September 2026 -- D-424, R-02. **E2202 retitled** from "`param` after `fn` or_
_top-level statement" to "`param` after `type`, `fn`, `const`, `readonly` or top-level_
_statement". The old title named one of the five forms a `param` must precede, and D-412_
_had already placed `const` and `readonly` in the top-level-code category without the_
_title following. A title carried in `ErrorCatalog.cs` and diffed by the D-316 agreement_
_gate cannot be corrected without the source edit in the same commit, which is why this_
_waited for the increment that gave E2202 its throw site. No code added or removed;_
_total stays at 120._

_Updated September 2026 -- D-424, R-03. **E4102 retitled** from "invalid `@minLength` /_
_`@maxLength` argument" to name `@minValue` and `@maxValue` alongside them, and its_
_description rewritten to match. R-03 asked whether the value pair needed a sibling code;_
_D-424 Decision 7 resolved it by widening instead. The four share one validation shape --_
_a numeric or integer literal argument checked against the param's declared type -- and_
_differ only in the argument's type. A code per decorator pair scales badly against a_
_seven-decorator set and would leave `@pattern` wanting an eighth. The row is wider than_
_its neighbours, which is a formatting cost worth paying for a title that can be grepped_
_by decorator name. No code added or removed; total stays at 120._

_Updated September 2026 -- description-only corrections authorised by D-424; no code_
_added, removed or retitled here, so the D-316 agreement gate is unaffected and the total_
_stays at 120. E4002's description now names all four conditions the code carries, one of_
_which -- a wrong argument count on `@secure` or `@pattern` -- lands here only because_
_§19's Decorators table assigns E4101 to `@allowed` and E4102 to the four length and_
_value constraints and gives those two decorators no code of their own. E4001's and_
_E4101's source lines record their first throw sites. E4201's description dropped the_
_claim that a function-parameter decorator "is written inline": §12 has no decorator_
_production and never had one, and D-424 Decision 2 makes a decorator there E4002._

_Initial allocation: 94 codes across 7 categories. All `pre-release` until v1.0 ships. Authority: ADR-0014 (numbering scheme) and ADR-0017 (stability rule)._

_Updated May 2026 — count corrected from a stale "86 codes" to the actual 94 codes present in the summary index and full entries. No codes were added in this edit; the footer total had not been updated as codes accrued. The 7-category structure (E0xxx–E9xxx) is unchanged._

_Updated June 2026 — Sprint 4 Increment C added the `for...in` iteration diagnostics E0501–E0504 in the previously empty E05xx sub-block of the Type category, bringing the total to 98 codes._

_Updated June 2026 — Sprint 4 Increment E added E0505 (non-exhaustive switch expression) to the E05xx sub-block of the Type category, bringing the total to 99 codes._

_Updated June 2026 — D-315: E2211 retitled to `break` inside `select` and E2212 retitled to `break` / `continue` outside a loop, reflecting the asymmetric resolution. Both codes pre-existed; no new codes were added by this edit._

_Updated June 2026 (interlude A, D-316) — canonical total corrected from a stale "99 codes" to the actual 103 present in the summary index and `ErrorCatalog`. Four codes had accrued without a footer count update: E0205 (Sprint 3), E1102 (Sprint 3), E2211 and E2212 (Sprint 4, D-315). No codes were added, removed or renumbered by this edit; the drift was in the prose total alone. A standing total line has been added above and the count is now gated by `Grob.Consistency.Tests` so this class of drift cannot recur silently._

_Updated June 2026 — Sprint 5 Increment B added the four named-argument call-site diagnostics E0008–E0011 (named-before-positional, naming a required parameter, duplicate named argument, unknown parameter name) in the E00xx sub-block of the Type category, bringing the total to 107 codes. Source decision D-318 (D-113)._

_Updated June 2026 — Sprint 5 correctness increment added E1103 (reserved identifier used as a binding name) in the E11xx sub-block of the Name resolution category, bringing the total to 108 codes. The code covers both `select` (D-320) and `formatAs` (D-282) — D-282's reserved-identifier rule had shipped with no code. Source decision D-320._

_Updated August 2026 — description-only correction authorised by D-418. E0402's description illustrated the code with `sort<U: Comparable>`, a declaration-site constraint syntax v1 does not have and that D-418 rules out: constraints are declared per-signature by the native owning the type parameter, never in Grob source. Re-illustrated with the real v1 case — `csv.Table.mapAs<T>()` constraining `T` to an array of named struct types. No code added, removed or retitled; the D-316 agreement gate is unaffected and the total stays at 121._

_Updated August 2026 — description-only correction authorised by D-414. E4202's description said the parameter group closes at "a line" that is neither a `param` declaration nor a decorator; §19 says a **significant** line, blank and comment-only lines excluded. Left unqualified it contradicted D-413's requirement that `grob fmt` insert a blank line around a decorated declaration, which would have read as closing the group and making the next `param` an ordering error. Inert today — E4202 has no throw site and is retirement-pending — but wrong if the retirement slips. **Also recorded, and not fixable here:** E4201's title ("`param` block syntax error") and E4202's ("`param` after `param` block ends") both name a form D-410 retired. Titles are carried in `ErrorCatalog.cs` and diffed by the D-316 agreement gate, so a title change needs the source edit in the same commit; both are deferred to the increment that implements the braceless grammar. No code added, removed or retitled here; total stays at 121._

_Updated August 2026 — description-only corrections authorised by D-412; no code added, removed or retitled, so the D-316 agreement gate is unaffected and the total stays at 121. E1102's description gains `param` to the list of binding-introducing forms sharing the top-level name space, and its source line records D-412's extension of D-324. E2202's description names `const` and `readonly` among the forms a `param` must precede, D-412 having placed them in the top-level-code category, and records that a coincident E1102 collision is suppressed in favour of this ordering error._

_Updated August 2026 — description-only corrections authorised by D-410 and D-411; no code added, removed or retitled, so the D-316 catalog-to-registry agreement gate is unaffected and the total stays at 121. E4001's description enumerated the four decorators of D-102; it now names the seven of D-411 and flags `@pattern` as specified-not-yet-built. E4201's description required `:=` before a param default — wrong against §19, the formatter's operator table and all eleven validation scripts, every one of which uses `=`; `:=` declares and assigns a new binding and has never been valid in a `param` declaration in either grammar. E4202 is marked retirement-pending: under D-410's braceless grammar its condition is a subset of E2202's, and both the removal and E2202's title widening are deferred to the increment that lands the grammar, since a title change or a removal needs the `ErrorCatalog` edit in the same commit. D-410 also clarifies ADR-0017 for the pre-release case it never covered: a `pre-release` code that never shipped may be removed outright, and its number is permanently burned — never reused, exactly as for a retired shipped code. E2202's and E4002's descriptions are aligned to the braceless terminology in the same pass ("`param` declarations", not "`param` blocks"); both are description-only and neither title moves._

_Updated July 2026 — Sprint 7 Increment A added two codes: E0014 (`throw` operand is not a `GrobError` subtype) in the E00xx sub-block of the Type category, and E5904 (unhandled exception reached the top level) in the E59xx sub-block of the Runtime category, bringing the total from 112 to 114. E5904's `Throws` leaf is `GrobError` (a new `GrobErrorLeaf` member) rather than one of the ten typed leaves — the code re-raises whatever the script itself threw, so it carries no single fixed leaf the way every other Runtime code does. Allocated per `allocating-an-error-code` (D-330/D-318 precedent for a dedicated construction/throw-site code over folding into an ill-fitting existing one)._

_Updated July 2026 — Sprint 7 Increment B added two codes: E0015 (catch type is not a `GrobError` subtype) in the E00xx sub-block of the Type category, and E2213 (duplicate `catch` for the same type) in the E22xx sub-block of the Syntax category, bringing the total from 114 to 116. Both dedicated over folding into an existing code (E0001 and E2205 respectively), per the E0014/E0011–E0013 precedent. The increment's own hand-off had said the prior count was "112 → 113" — the live registry and `ErrorCatalog` both showed 114 (Increment A added two codes, not one); this edit reconciles to the live total rather than the stale prompt arithmetic._

_Updated July 2026 — Sprint 8 Increment A added one code: E1004 (namespace used as a value) in the E10xx sub-block of the Name resolution category, bringing the total from 116 to 117. The increment's other new-diagnostic arm (`math.nope()`, unknown namespace member) folds into the pre-existing, previously-unused E1003 ("undefined module") rather than allocating a new code — confirmed against `allocating-an-error-code`'s Step 1 before minting E1004. Source decision D-342._

_Updated July 2026 — Sprint 8 Increment D added one code: E0601 (invalid `guid` string literal) — the first entry in the previously empty E06xx sub-block of the Type category, bringing the total from 117 to 118. Dedicated rather than folded into E5701 (the existing `guid.parse` runtime `ParseError` code): E5701 is `Runtime` category and ADR-0014's category scheme forbids reusing a runtime code for a compile-time diagnostic — the fold-versus-new judgement the increment's own kickoff prompt surfaced and leaned dedicated on. Source decision D-149._

_Updated July 2026 — map-literal construction (`map<K, V>{ ... }`) added one code: E0016 (duplicate key in map literal) in the E00xx sub-block of the Type category, bringing the total from 118 to 119. Dedicated rather than folded into E0010 (duplicate named argument, call-site only), E2208 (duplicate field name, `type` declaration only) or E2213 (duplicate `catch`, exception-handling only) — none of the three existing duplicate-entry codes covers a map-literal entry, confirmed against the live registry before allocating, per the E0014/E0015 precedent for a distinct, more-actionable construction-site code. Source decision D-376._

_Updated July 2026 — correctness batch (runtime error taxonomy) added two codes in the E59xx sub-block of the Runtime category: E5905 (result exceeds maximum size) and E5906 (sort key type does not implement Comparable), bringing the total from 119 to 121. Both repoint wrong-category misuses found while the two codes involved were still `pre-release`: D-366's allocation-ceiling guard (`string.repeat`/`padLeft`/`padRight`) had reused E5101 ("array index out of range") for a size limit, not a bounds violation; D-371's `GrobValueComparer` sort-key comparator had reused the compile-time E0004 ("argument type mismatch") for a runtime fault. E5101 and E0004 are retained, unretired, for their legitimate call sites. Neither existing code fit either condition (Step 1 of `allocating-an-error-code` — confirmed against the live registry before allocating). Source decision D-382._

_Updated August 2026 — D-415: the braceless `param` declaration grammar (D-410) implemented. E4201 given its first throw site, on the D-407 pattern — a missing type annotation, a decorator not followed by `param` and a default introduced with `:=` instead of `=` are now reported as E4201 rather than the generic E2001. A fourth throw site, and the one description-only widening in this pass: a top-level decorator not followed by a newline. §19's production is `{ decorator newline } "param" ...`, but the shared decorator scanner ended each decorator with a zero-or-more newline skip, so `@secure param token: string` parsed clean; the newline is now required at the top level and still not required in a function parameter list, each pinned by its own test. No title or status moves and no code is added or removed, so the D-316 agreement gate is unaffected. E4201 retitled from "`param` block syntax error" to "`param` declaration syntax error" in the same commit as the `ErrorCatalog.cs` edit, closing the deferral D-414 recorded and keeping the D-316 agreement gate green. No code added or removed; total stays at 121. E4202 is unaffected — its removal and E2202's title widening remain deferred to the Sprint 10 increment that implements ordering enforcement, per D-410/D-414._

_Updated November 2026 — the `regex` increment (D-440) added one code: E0602 (invalid regex pattern), the second entry in the E06xx sub-block of the Type category, beside E0601, bringing the total from 120 to 121. D-432 Decision 5 specified it and D-316 required it to be minted with its source. No existing code fits: E0601 is `guid`-specific, and E5702 is a Runtime-category code that ADR-0014 keeps off compile-time diagnostics. E0204 also gains a sentence: a named type's properties are read-only (D-440), with no code added._

_Updated November 2026 — D-445: E5303's description named `fs.read()`, a function that has never existed; it now names `fs.readText()`. No title changed and no code added: the two `fs` codes D-445 calls for are minted by the `fs` increment with their source (D-316, R-52). Count unchanged at 121._

_Updated December 2026 — D-469: E0204's description names the properties of the built-in types (the array, string and map properties) beside a named type's, since an assignment to one is refused with it. No title changed and no code added. Count unchanged at 122._

_Updated December 2026 — D-473 added one code: E0207 (constant expression cannot be evaluated), the next free entry in the E02xx sub-block of the Type category, beside E0205's constant-form rule, bringing the total from 122 to 123. A `const` that overflowed or divided by zero stopped the compiler with an internal error, and one that divided a `float` by zero folded to Infinity or NaN where the same operation raises E5004 or E5005 at run time. No existing code fits: E5001 to E5005 are Runtime-category codes, and E0205 refuses an expression that is not of constant form._

_Updated December 2026 — D-473 added a second code: E0018 (indexed value has no index), the next free entry in the E00xx sub-block of the Type category, beside E0017, bringing the total from 123 to 124. An index on a receiver of a known type other than an array or a map, such as `one[0]` with `one` an `int`, compiled and then faulted in the VM; it is now rejected at compile time. No existing code fits: E0001 compares a value with the type it is expected to have, and no type is expected of a receiver._
