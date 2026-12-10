using System.Collections.Immutable;
using System.Text;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Functions;
using Calc.Core.Lexing;
using Calc.Core.Units;

namespace Calc.Core.Parsing;

/// <summary>
/// A Pratt (precedence-climbing) parser that turns a token list into an
/// expression tree. Malformed input raises a <see cref="CalcError"/> of kind
/// <see cref="ErrorKind.Parse"/>.
/// </summary>
public sealed class Parser
{
    private const int MaxSyntaxNesting = 512;

    private readonly IReadOnlyList<Token> _tokens;
    private readonly UnitRegistry _units;
    private int _pos;
    // Tracks whether the parser is currently inside an underscore-lambda body. When
    // true, TokenKind.Underscore in ParsePrefix becomes Identifier("_"); when false,
    // a bare `_` outside a lambda context is a parse error.
    private bool _inUnderscoreLambdaBody;
    // Tracks whether the parser is currently parsing a comprehension source expression.
    // When true, 'if' is NOT treated as a function argument so that the comprehension
    // filter clause 'if pred' is not accidentally consumed as part of the source.
    private bool _inComprehensionSource;
    // When true, the parser is reading the dimensionless coefficient of a `unit`
    // definition; postfix unit attachment is suppressed so the trailing unit
    // expression is not swallowed into the coefficient (P2-014). Save/restore in
    // ParseCoefficientExpr, mirroring _inComprehensionSource.
    private bool _inUnitCoefficient;
    // Names currently in lexical scope: caller-seeded known bindings (e.g. a REPL
    // session's already-bound names, for cross-line continuity) plus top-level
    // let/function names, function parameters, local lets, and lambda parameters
    // accumulated as parsing proceeds. Consulted by CanStartArgument so a bound name
    // that collides with a unit symbol (e.g. `A` = Ampere) is still accepted as a
    // function argument — `det A` — per spec §920 ("a variable in scope shadows the
    // same-named unit"). P1-032. Mutable: nested scopes swap in a copy and restore it
    // on exit (PushScope/PopScope), mirroring the _inUnderscoreLambdaBody save/restore
    // idiom already used in this class.
    private HashSet<string> _boundNames;
    // Subset of _boundNames known to hold user-defined functions. Bracket syntax is
    // otherwise ambiguous after an identifier (`f [1,2]` versus `v[1,2]`), so this
    // small amount of runtime/parser context preserves value indexing while allowing
    // bracket literals as arguments to user functions (P3-021).
    private HashSet<string> _callableNames;

    /// <summary>Initializes a parser over a tokenized source.</summary>
    /// <param name="tokens">The tokens to parse, terminated by <see cref="TokenKind.Eof"/>.</param>
    public Parser(IReadOnlyList<Token> tokens) : this(tokens, new UnitRegistry()) { }

    /// <summary>Creates a parser with an explicit unit registry (test seam).</summary>
    /// <param name="tokens">The tokens to parse, terminated by <see cref="TokenKind.Eof"/>.</param>
    /// <param name="units">The unit registry for resolving unit names in unit expressions.</param>
    public Parser(IReadOnlyList<Token> tokens, UnitRegistry units) : this(tokens, units, null) { }

    /// <summary>
    /// Creates a parser seeded with names already bound in an outer scope (e.g. a REPL
    /// session's environment), so a bound name that collides with a unit symbol is
    /// treated as a function argument rather than a postfix unit attachment (spec §920,
    /// P1-032).
    /// </summary>
    /// <param name="tokens">The tokens to parse, terminated by <see cref="TokenKind.Eof"/>.</param>
    /// <param name="units">The unit registry for resolving unit names in unit expressions.</param>
    /// <param name="knownBindings">Names already in scope, or <see langword="null"/> for none.</param>
    public Parser(IReadOnlyList<Token> tokens, UnitRegistry units, IEnumerable<string>? knownBindings)
        : this(tokens, units, knownBindings, null) { }

    /// <summary>
    /// Creates a parser seeded with live binding names and the subset known to be
    /// callable. This disambiguates bracket arguments from postfix indexing.
    /// </summary>
    /// <param name="tokens">The tokens to parse.</param>
    /// <param name="units">The unit registry used for unit expressions.</param>
    /// <param name="knownBindings">Names already in scope.</param>
    /// <param name="knownCallables">Bound names whose values are functions.</param>
    public Parser(
        IReadOnlyList<Token> tokens,
        UnitRegistry units,
        IEnumerable<string>? knownBindings,
        IEnumerable<string>? knownCallables)
    {
        ValidateSyntaxNesting(tokens);
        _tokens = tokens;
        _units = units;
        _boundNames = knownBindings is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : new HashSet<string>(knownBindings, StringComparer.Ordinal);
        _callableNames = knownCallables is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : new HashSet<string>(knownCallables, StringComparer.Ordinal);
    }

    private static void ValidateSyntaxNesting(IReadOnlyList<Token> tokens)
    {
        var depth = 0;
        foreach (var token in tokens)
        {
            if (token.Kind is TokenKind.LParen or TokenKind.LBracket or TokenKind.LBrace)
            {
                depth++;
                if (depth > MaxSyntaxNesting)
                {
                    throw new CalcError(
                        ErrorKind.Parse,
                        token.Span,
                        $"expression nesting depth exceeds the safety limit of {MaxSyntaxNesting}",
                        hint: "split the expression into intermediate let bindings");
                }
            }
            else if (token.Kind is TokenKind.RParen or TokenKind.RBracket or TokenKind.RBrace)
            {
                depth = Math.Max(0, depth - 1);
            }
        }
    }

    private Token Current => _tokens[_pos];

    /// <summary>
    /// Parses a complete program: a sequence of statements separated by <c>;</c>
    /// or newlines. Redundant and trailing separators are tolerated and produce no
    /// statement; a comment-only or empty program yields zero statements.
    /// </summary>
    /// <returns>The parsed <see cref="Ast.Program"/>.</returns>
    /// <exception cref="CalcError">A statement was malformed.</exception>
    public Ast.Program ParseProgram()
    {
        var statements = ImmutableArray.CreateBuilder<Expr>();

        SkipSeparators();
        while (Current.Kind != TokenKind.Eof)
        {
            var statement = ParseStatement();
            statements.Add(statement);
            RecordBinding(statement); // later statements may reference this name (P1-032)

            // After a statement, the next token must be a separator or end-of-input.
            if (Current.Kind is not (TokenKind.Semicolon or TokenKind.Newline or TokenKind.Eof))
            {
                throw new CalcError(ErrorKind.Parse, Current.Span, $"unexpected token '{Current.Lexeme}'");
            }

            SkipSeparators();
        }

        return new Ast.Program(statements.ToImmutable());
    }

    // Adds a let-binding or function-definition statement's bound name to the current
    // scope so later sibling statements (and, inside a body, the return expression) can
    // reference it as an argument even when it collides with a unit symbol (P1-032). A
    // no-op for non-binding statements (e.g. a bare expression statement).
    private void RecordBinding(Expr statement)
    {
        switch (statement)
        {
            case LetBinding lb:
                _boundNames.Add(lb.Name);
                if (IsLikelyCallable(lb.Value))
                {
                    _callableNames.Add(lb.Name);
                }
                else
                {
                    _callableNames.Remove(lb.Name);
                }

                break;
            case FunctionDefinition fd:
                _boundNames.Add(fd.Name);
                _callableNames.Add(fd.Name);
                break;
        }
    }

    private bool IsLikelyCallable(Expr expr) => expr switch
    {
        ArrowLambda => true,
        Identifier id => BuiltinFunctions.IsBuiltin(id.Name)
            || HigherOrderFunctions.IsHigherOrder(id.Name)
            || _callableNames.Contains(id.Name),
        _ => false,
    };

    // Enters a nested lexical scope that additionally binds `names` (function
    // parameters, lambda parameters). Returns the outer set so the caller can restore
    // it via PopScope. Copying on enter and restoring on exit makes shadowing correct
    // (a parameter shadowing an outer bound name is dropped when the scope exits,
    // leaving the outer binding intact) and confines local-let additions made during
    // the scope to that scope only.
    private (HashSet<string> BoundNames, HashSet<string> CallableNames) PushScope(IEnumerable<string> names)
    {
        var outer = (BoundNames: _boundNames, CallableNames: _callableNames);
        _boundNames = new HashSet<string>(outer.BoundNames, StringComparer.Ordinal);
        _callableNames = new HashSet<string>(outer.CallableNames, StringComparer.Ordinal);
        foreach (var name in names)
        {
            _boundNames.Add(name);
            _callableNames.Remove(name);
        }

        return outer;
    }

    private void PopScope((HashSet<string> BoundNames, HashSet<string> CallableNames) outer)
    {
        _boundNames = outer.BoundNames;
        _callableNames = outer.CallableNames;
    }

    // The soft keyword string for the `unit` statement (lexes as Identifier).
    private const string UnitKeyword = "unit";

    // The soft keyword string for the `load` statement (lexes as Identifier).
    private const string LoadKeyword = "load";

    // The soft keyword string for the `withUnit` special form (lexes as Identifier).
    private const string WithUnitKeyword = "withUnit";

    // The synthetic parameter name used for underscore lambdas (_ * 2 → (x -> x * x)).
    // Using "_" (which is already reserved as a word and not a valid user identifier) means it
    // cannot collide with any name in scope. A future invocation pass (P3-010) binds to this name.
    private const string SyntheticLambdaParam = "_";

    // A statement is a 'let' binding, a 'unit' definition, a 'load' statement,
    // or a bare expression.
    private Expr ParseStatement()
    {
        if (Current.Kind == TokenKind.Let)
        {
            return ParseLet();
        }

        // `unit` is a soft keyword (lexes as Identifier). At top-level statement
        // position it introduces a custom-unit definition (spec §6).
        if (Current.Kind == TokenKind.Identifier && Current.Lexeme == UnitKeyword)
        {
            return ParseUnitDefinition();
        }

        // `load` is a soft keyword (lexes as Identifier). At top-level statement
        // position it introduces a data-file load (spec §11).
        if (Current.Kind == TokenKind.Identifier && Current.Lexeme == LoadKeyword)
        {
            return ParseLoad();
        }

        return ParseExpr(0);
    }

    // loadstmt = 'load' STRING        (string-literal-only argument, spec §11)
    private Expr ParseLoad()
    {
        var loadToken = Advance(); // consume the `load` soft keyword

        if (Current.Kind != TokenKind.String)
        {
            throw new CalcError(
                ErrorKind.Parse,
                Current.Span,
                "load requires a string-literal path",
                hint: "use load \"file.csv\"");
        }

        var pathToken = Advance();
        return new Ast.LoadStatement(pathToken.Lexeme)
        {
            Span = new Ast.SourceSpan(loadToken.Span.Line, loadToken.Span.Column,
                pathToken.Span.Column + pathToken.Span.Length - loadToken.Span.Column,
                loadToken.Span.FileName),
        };
    }

    // unitdef = 'unit' NAME '=' [ coefficient ] UnitExpr (top-level only, spec §6)
    // The new NAME is validated, checked for built-in/user collision, and then the
    // RHS dimension is computed and registered IMMEDIATELY so subsequent statements
    // in the same program can use the new unit name.
    private Expr ParseUnitDefinition()
    {
        var unitToken = Advance(); // consume the `unit` soft keyword

        if (Current.Kind != TokenKind.Identifier)
        {
            throw new CalcError(ErrorKind.Parse, Current.Span, "expected a unit name after 'unit'");
        }

        var nameToken = Advance();
        var name = nameToken.Lexeme;

        // The new name must not itself be a reserved word.
        ReservedWords.Validate(name, nameToken.Span);

        // Collision checks (spec §391-392).
        if (_units.IsBuiltin(name))
        {
            throw new CalcError(
                ErrorKind.UnitRedefinition, nameToken.Span,
                $"cannot redefine built-in unit '{name}'",
                hint: "choose a new name; built-in units are immutable");
        }

        if (_units.IsUserDefined(name))
        {
            throw new CalcError(
                ErrorKind.UnitRedefinition, nameToken.Span,
                $"unit '{name}' is already defined",
                hint: "a user unit cannot be redefined");
        }

        Expect(TokenKind.Equals, "expected '=' in unit definition");

        // Optional leading coefficient. A bare unit RHS begins with an Identifier
        // (kg*m/s^2); a coefficient begins with a number or '(' — an arbitrary
        // constant-foldable value sub-expression: (2*pi/60), 2*3, 0.001. It is parsed
        // but NOT folded here (the parser has no evaluator); RegisterUserUnit folds it
        // at eval time. Absent coefficient defaults to the literal 1.
        Expr coefficient = new NumberLiteral(1m, IsInteger: true) { Span = Current.Span };
        if (Current.Kind is TokenKind.Integer or TokenKind.Float or TokenKind.LParen)
        {
            coefficient = ParseCoefficientExpr();
        }

        // RHS unit expression: resolves every atom against the registry immediately,
        // so an unknown RHS unit fails here with ErrorKind.UnknownUnit.
        var unitExpr = ParseUnitExpr();

        // Register the name and its coefficient-INDEPENDENT dimension now so later
        // statements in this parse resolve it (dimension exponents don't need the
        // coefficient). The numeric Scale is a base (coefficient = 1) placeholder here;
        // Evaluator.RegisterUserUnit finalizes it before the unit is ever used.
        var dimension = ComputeUnitDefinitionDimension(unitExpr, name);
        _units.RegisterUnit(name, dimension);

        return new UnitDefinition(name, coefficient, unitExpr)
        {
            Span = SpanOf(unitToken.Span, unitExpr),
        };
    }

    // Parse the dimensionless coefficient of a unit definition as an arbitrary value
    // sub-expression, with postfix unit attachment suppressed (via _inUnitCoefficient)
    // so the trailing unit expression is left for ParseUnitExpr rather than being
    // swallowed into the coefficient. Returns an unevaluated Expr; RegisterUserUnit
    // folds it to a real scale at eval time (arithmetic, pi/e/tau/phi, div-by-zero,
    // overflow, and type checks are all reused from the evaluator, not duplicated here).
    private Expr ParseCoefficientExpr()
    {
        var saved = _inUnitCoefficient;
        _inUnitCoefficient = true;
        try
        {
            return ParseExpr(0);
        }
        finally
        {
            _inUnitCoefficient = saved;
        }
    }

    // withunit_expr = 'withUnit' unit_expr expr   (spec §2158, syntactically special)
    // arg1 parses as a UnitExpr (same parser as the RHS of '=>'); arg2 parses as an
    // ordinary value expression at the Application floor so a trailing infix operator
    // is NOT swallowed into the value (mirrors function-argument binding).
    private Expr ParseWithUnit()
    {
        var keyword = Advance(); // consume the 'withUnit' soft keyword
        var unit = ParseUnitExpr();                        // resolves atoms → UnknownUnit on bad unit
        var value = ParseExpr(BindingPower.Application);   // stops before any trailing infix operator
        return new WithUnit(unit, value) { Span = SpanOf(keyword.Span, value) };
    }

    // Fold a UnitExpr into a single UnitDimension for registration. Mirrors the
    // evaluator's RegisterUserUnit fold (which resolves at eval time from the same
    // registry); we duplicate the fold here so the parser can register the unit name
    // immediately and allow subsequent statements to resolve it. DisplayName is set to
    // `name` so that values bearing the new unit display it by its defined name. The
    // coefficient is NOT folded here (P2-014): it may be an arbitrary expression that
    // only the evaluator can fold, so this dimension carries a base (x1) Scale that
    // Evaluator.RegisterUserUnit overwrites before the unit is ever used.
    private UnitDimension ComputeUnitDefinitionDimension(UnitExpr unitExpr, string name)
    {
        UnitDimension? acc = null;
        foreach (var factor in unitExpr.Factors)
        {
            // ! justified: ParseUnitAtom already validated all names against the registry.
            var base_ = _units.Resolve(factor.Name)!.Value;
            // Drop the offset for compound/powered units; preserve it only for a
            // single-factor, exponent-+1 unit (analogous to BuildUnitDimension).
            var raised = base_.Pow(Math.Abs(factor.Exponent));
            var sign = factor.Exponent < 0 ? -1 : 1;

            if (acc is null)
            {
                acc = sign > 0
                    ? raised
                    : new UnitDimension(0, 0, 0, 0, 0, 0, 0, 0, 0, 1m, 0m, null).Combine(raised, -1);
            }
            else
            {
                acc = acc.Value.Combine(raised, sign);
            }
        }

        // ! justified: unitExpr.Factors is non-empty (ParseUnitExpr requires at least one).
        var dim = acc!.Value;
        return dim with { DisplayName = name, Offset = 0m };
    }

    // letbind   = 'let' ident { ident } '=' body
    // body      = { localLet ';' } returnExpr
    // Zero parameters → a value LetBinding (existing behaviour). One or more
    // parameters → a FunctionDefinition whose body is a block of local lets
    // terminated by a single return expression.
    private Expr ParseLet()
    {
        var letToken = Advance(); // consume 'let'

        // A reserved *keyword token* (let/if/then/else/true/false/NaN) appearing where a
        // binding name is expected is a reserved-word error, NOT a generic parse error
        // (spec §"Reserved Words"; the let-if and let-let examples both exit 3, not 2).
        // 'let' is checked here explicitly because IsReservedKeywordToken excludes it to
        // avoid false-positives in the parameter loop (where 'let' starts a body statement).
        if (Current.Kind == TokenKind.Let)
        {
            throw ReservedWordError(Current.Lexeme, Current.Span);
        }

        if (IsReservedKeywordToken(Current.Kind))
        {
            throw ReservedWordError(Current.Lexeme, Current.Span);
        }

        // Step 8 regression fix: `_` now lexes as TokenKind.Underscore rather than Identifier.
        // Reject it explicitly so `let _ = 5` continues to produce Error[reserved-word] (exit 3)
        // rather than a generic parse error (exit 2).
        if (Current.Kind == TokenKind.Underscore)
        {
            throw ReservedWordError("_", Current.Span);
        }

        if (Current.Kind != TokenKind.Identifier)
        {
            throw new CalcError(ErrorKind.Parse, Current.Span, "expected a name after 'let'");
        }

        // Soft keywords (for/in/unit/load/ans) and a bare '_' lex as identifiers;
        // reject them by lexeme. Embedded underscores (my_var) pass through.
        var nameToken = Advance();
        ReservedWords.Validate(nameToken.Lexeme, nameToken.Span);

        // Collect zero or more parameter names before '='. Each parameter is validated
        // the same way: a reserved keyword token or a reserved/'_' identifier is rejected.
        // 'let' is checked explicitly here (mirroring the binding-name check above) because
        // IsReservedKeywordToken excludes it to avoid false-positives in *body* statement
        // loops — but in parameter position, 'let' is unambiguously reserved.
        var parameters = ImmutableArray.CreateBuilder<string>();
        while (Current.Kind == TokenKind.Identifier || IsReservedKeywordToken(Current.Kind)
               || Current.Kind == TokenKind.Let || Current.Kind == TokenKind.Underscore)
        {
            if (Current.Kind == TokenKind.Let || IsReservedKeywordToken(Current.Kind))
            {
                throw ReservedWordError(Current.Lexeme, Current.Span);
            }

            // Step 8 regression fix: `_` lexes as Underscore; reject in param position
            // so `let f _ = 5` stays Error[reserved-word] (exit 3).
            if (Current.Kind == TokenKind.Underscore)
            {
                throw ReservedWordError("_", Current.Span);
            }

            var paramToken = Advance();
            ReservedWords.Validate(paramToken.Lexeme, paramToken.Span);
            parameters.Add(paramToken.Lexeme);
        }

        Expect(TokenKind.Equals, "expected '=' in let binding");

        // No parameters: an ordinary value binding (may bind a first-class lambda/function).
        if (parameters.Count == 0)
        {
            var value = ParseExpr(0);
            return new LetBinding(nameToken.Lexeme, value)
            {
                Span = SpanOf(letToken.Span, value),
            };
        }

        // One or more parameters: a function definition with a body block. Parameters
        // (and the function's own name) are in scope while the body is parsed, so a
        // param/name that collides with a unit symbol is treated as a bound value, not
        // a unit, inside the body (spec §920, P1-032).
        var savedScope = PushScope(parameters);
        _boundNames.Add(nameToken.Lexeme);
        _callableNames.Add(nameToken.Lexeme);
        FunctionBody body;
        try
        {
            body = ParseFunctionBody();
        }
        finally
        {
            PopScope(savedScope);
        }

        return new FunctionDefinition(nameToken.Lexeme, parameters.ToImmutable(), body)
        {
            Span = SpanOf(letToken.Span, body.Return),
        };
    }

    // body = INDENT { localLet NEWLINE } returnExpr DEDENT   (multi-line)
    //      | { localLet ';' } returnExpr                      (single-line)
    // After '=', if the first non-Newline token is Indent, we enter the indented
    // path. Multiple leading Newlines occur when a comment-only line precedes the
    // first body line (behavior 4): the comment's Newline is in the stream between
    // the header Newline and the Indent. NextNonNewlineIsIndent() scans past all
    // consecutive Newlines to find the first non-Newline token and checks whether
    // it is Indent, letting ParseIndentedBody consume them one-by-one via
    // SkipSeparators inside the INDENT-preceded loop.
    // Exactly one indented level is accepted in this slice (nested bodies + scope-leak
    // rules land in P1-020).
    private FunctionBody ParseFunctionBody()
    {
        if (Current.Kind == TokenKind.Newline && NextNonNewlineIsIndent())
        {
            return ParseIndentedBody();
        }

        return ParseInlineBody();
    }

    // Scans from _pos+1 forward, skipping Newline tokens, and returns true if the
    // first non-Newline token found is an Indent. Used to detect the indented-body
    // form even when comment-only lines inject extra Newlines between the header
    // Newline and the opening Indent.
    private bool NextNonNewlineIsIndent()
    {
        var index = _pos + 1;
        while (index < _tokens.Count && _tokens[index].Kind == TokenKind.Newline)
        {
            index++;
        }

        return index < _tokens.Count && _tokens[index].Kind == TokenKind.Indent;
    }

    // Raises UnitInFunctionBody when a `unit` soft keyword appears at statement
    // position inside a function body. Called at body-statement boundaries.
    private void RejectUnitInBody()
    {
        if (Current.Kind == TokenKind.Identifier && Current.Lexeme == UnitKeyword)
        {
            throw new CalcError(
                ErrorKind.UnitInFunctionBody, Current.Span,
                "'unit' definitions are not allowed inside a function body",
                hint: "define units at the top level; they are global (spec §6)");
        }
    }

    // The pre-existing inline path: leading body statements (local 'let' bindings
    // and nested function definitions, both produced by ParseLet) separated by
    // ';'/newline, then a single return expression (spec §8).
    private FunctionBody ParseInlineBody()
    {
        var statements = ImmutableArray.CreateBuilder<Expr>();

        // Body statements are local 'let' bindings and nested function definitions
        // (both produced by ParseLet, both starting with 'let'); the final
        // expression is the return value (spec §8).
        while (Current.Kind == TokenKind.Let)
        {
            var local = ParseLet();
            statements.Add(local);
            RecordBinding(local); // visible to later body statements / the return expr (P1-032)
            ExpectSeparator("expected ';' between statements in a function body");
        }

        // Reject `unit` at the return-expression position (top-level only, spec §6).
        RejectUnitInBody();

        var returnExpr = ParseExpr(0);
        return new FunctionBody(statements.ToImmutable(), returnExpr);
    }

    // INDENT { (localLet NEWLINE SkipSeparators) } returnExpr SkipSeparators DEDENT
    // Consume the opening Newline+INDENT, parse zero or more local 'let' lines
    // (each terminated by a Newline, with optional blank lines skipped between
    // statements), then the return expression, then the closing DEDENT.
    //
    // SkipSeparators calls after ExpectSeparator and before Expect(Dedent) absorb
    // any blank-line Newline tokens that land in the stream (behavior 3: blank lines
    // inside a block do not terminate the block).
    private FunctionBody ParseIndentedBody()
    {
        Advance();                          // consume the first Newline before INDENT
        // Skip any additional Newlines between the header and INDENT: these arise
        // when comment-only lines precede the first body line (behavior 4). Each
        // such comment emits a Newline into the stream, so we may see:
        //   header Newline [Newline…] Indent bodyLine …
        SkipSeparators();
        Expect(TokenKind.Indent, "expected an indented block");

        var statements = ImmutableArray.CreateBuilder<Expr>();
        while (Current.Kind == TokenKind.Let)
        {
            // Body statements: local 'let' bindings and nested function definitions
            // (both produced by ParseLet). Both types are scoped to the body and do
            // not leak (spec §8).
            var local = ParseLet();
            statements.Add(local);
            RecordBinding(local); // visible to later body statements / the return expr (P1-032)
            ExpectSeparator("expected a newline between statements in a function body");

            // Skip any blank lines between statements (behavior 3).
            SkipSeparators();
        }

        // Reject `unit` at the return-expression position (top-level only, spec §6).
        RejectUnitInBody();

        var returnExpr = ParseExpr(0);

        // Skip blank lines between the return expression and the closing DEDENT
        // (behavior 3: trailing blank lines inside a block do not close the block).
        // The post-pass emits DEDENT *before* the NEWLINE that ends the last
        // body line, so the stream is:
        //   … returnExpr DEDENT NEWLINE(block-closing) <next-top-level-token> …
        // After Expect(Dedent) the NEWLINE is left in the stream, where
        // ParseProgram's post-statement separator check picks it up normally.
        // When the file ends inside a block (EOF-flushed DEDENT case) there is no
        // closing NEWLINE: SkipSeparators is a no-op and Expect(Dedent) finds the
        // DEDENT directly.
        SkipSeparators();

        Expect(TokenKind.Dedent, "expected the function body to close (dedent)");
        return new FunctionBody(statements.ToImmutable(), returnExpr);
    }

    // Consume one required statement separator (';' or newline) after a local let
    // inside a function body. A missing separator is a parse error.
    private void ExpectSeparator(string message)
    {
        if (Current.Kind is not (TokenKind.Semicolon or TokenKind.Newline))
        {
            throw new CalcError(ErrorKind.Parse, Current.Span, message);
        }

        Advance();
    }

    // Consume any run of statement separators (';' and newlines), so leading,
    // redundant, and trailing separators all collapse to nothing.
    private void SkipSeparators()
    {
        while (Current.Kind is TokenKind.Semicolon or TokenKind.Newline)
        {
            Advance();
        }
    }

    // Precedence climbing: parse a prefix (with application), then:
    // 1. Check for a postfix unit attachment (bp 24) if the floor allows it and the
    //    next token is an Identifier. This makes `f 5 m` parse as `(f 5) m` because
    //    arguments are parsed at the Application floor (30), where 24 < 30 suppresses
    //    the postfix; the outer call (minBp = 0) attaches the unit to the already-folded
    //    application node.
    // 2. Fold in any infix operator whose left binding power is at least minBp.
    private Expr ParseExpr(int minBp)
    {
        var left = ParseApplication();

        // Postfix indexing (spec §5 level 2): v[i], and chained postfix field access
        // after indexing (v[0].x). Left-associative so v[0][1] and v[0].x[1].y nest.
        // Binding power 28 is greater than unit attachment (26) and less than application (32),
        // so indexing binds tighter than unit attachment: (v[0]) m — not v[(0 m)].
        while (BindingPower.Indexing >= minBp && Current.Kind is TokenKind.LBracket or TokenKind.Dot)
        {
            if (Current.Kind == TokenKind.Dot)
            {
                left = ParseFieldAccessStep(left);
                continue;
            }

            Advance(); // consume '['
            var indexExpr = ParseExpr(0);

            // Optional second index for 2-D matrix indexing: M[i, j]. At most two
            // indices are supported; a third (M[i, j, k]) is a parse error because
            // after the second index the Expect below sees ',' instead of ']'.
            Expr? secondIndex = null;
            if (Current.Kind == TokenKind.Comma)
            {
                Advance(); // consume ','
                secondIndex = ParseExpr(0);
            }

            var closeToken = Current;
            Expect(TokenKind.RBracket, "expected ']' after index (matrices use at most two indices, M[i, j])");
            left = new Indexing(left, indexExpr, secondIndex)
            {
                Span = new SourceSpan(left.Span.Line, left.Span.Column,
                    closeToken.Span.Column + closeToken.Span.Length - left.Span.Column,
                    left.Span.FileName),
            };
        }

        // First-class function application on indexed/field expressions: `fns[0] 5`, `v[0].fn 5`.
        // Runs after postfix indexing/field-access so `f v[0]` still parses as `(f v)[0]` and
        // `v[0] m` still attaches the unit `m` (CanStartArgument excludes unbound units).
        if (BindingPower.Application >= minBp
            && left is Indexing or FieldAccess
            && CanStartArgument(left, allowNegativeArg: false))
        {
            left = ParseApplicationTail(left, startsWithParen: false);
        }

        // Postfix unit attachment (spec §5 level 3): only fires when
        //   (a) the binding-power floor allows it (24 >= minBp), AND
        //   (b) the next token is an Identifier.
        // The registry check for unknown units is deliberately left inside ParseUnitAtom
        // (unchanged), so `5 zorp` still raises ErrorKind.UnknownUnit at 'zorp'.
        // The bare Identifier check (not registry-resolving) means `f x` (where x is
        // not a unit) would also enter ParseUnitExpr and raise UnknownUnit — but that
        // case never reaches here: ParseApplication has already consumed all argument
        // identifiers before ParseExpr inspects the postfix position.
        if (!_inUnitCoefficient && BindingPower.UnitAttachment >= minBp && Current.Kind == TokenKind.Identifier)
        {
            var unit = ParseUnitExpr(allowValueBreak: true);
            left = new UnitAttachment(left, unit) { Span = SpanOf(left, unit) };
        }

        while (true)
        {
            // Forward pipeline '|>': left-associative, feeds left into right as its final arg.
            if (Current.Kind == TokenKind.PipeForward && BindingPower.Pipeline.L >= minBp)
            {
                var operatorSpan = Current.Span;
                Advance(); // consume '|>'
                var right = ParseExpr(BindingPower.Pipeline.R);
                left = new PipelineExpr(left, right, operatorSpan) { Span = SpanOf(left, right) };
                continue;
            }

            // Conversion '=>': infix at Conversion.L, but its right operand is a UNIT
            // expression, not a value expression. Handled separately because PeekInfix
            // only models value-producing binary operators.
            if (Current.Kind == TokenKind.FatArrow && BindingPower.Conversion.L >= minBp)
            {
                Advance(); // consume '=>'
                var target = ParseUnitExpr(); // reuse the P2-001 unit parser
                left = new UnitConversion(left, target) { Span = SpanOf(left, target) };
                continue;
            }

            // Bare range '..' (spec §7): produces a RangeLiteral usable as a value or a
            // comprehension/construction source. Lowest value precedence; the step form
            // a..s..b folds into a single node via ParseRangeTail.
            if (Current.Kind == TokenKind.DotDot && BindingPower.Range.L >= minBp)
            {
                left = ParseRangeTail(left);
                continue;
            }

            if (PeekInfix() is { } infix && infix.L >= minBp)
            {
                var operatorSpan = Current.Span; // capture before Advance moves past the operator
                Advance(); // consume the operator
                var right = ParseExpr(infix.R);
                left = new BinaryOp(left, infix.Op, right, operatorSpan) { Span = SpanOf(left, right) };
                continue;
            }

            break;
        }

        return left;
    }

    // Parse a prefix atom, then greedily fold space-/paren-separated arguments while
    // the callee is an Identifier (only identifiers can be functions in this slice)
    // and the next token can begin an argument. Left-associative: `f x y` =>
    // App(App(f, x), y). Each argument is parsed via ParsePrefix so it picks up its
    // own prefix operators (unary minus, etc.) — `abs -42` becomes App(abs, Negate(42)).
    // Restricting the loop to an Identifier callee prevents `10 - 2` from being
    // mistaken for application: the `-` infix operator is left for the infix loop.
    private Expr ParseApplication()
    {
        var startsWithParen = Current.Kind == TokenKind.LParen;
        var callee = ParsePrefix();
        return ParseApplicationTail(callee, startsWithParen);
    }

    private Expr ParseApplicationTail(Expr callee, bool startsWithParen)
    {
        var calleeSpan = callee.Span;
        var lastArgWasJuxtaposition = false;

        // First-class callable expressions: identifiers, accumulated applications,
        // lambdas, record field accesses, indexed expressions, and parenthesized
        // conditionals/pipelines. Literals, arithmetic/unary ops, vectors, records,
        // and unit attachments are not directly applicable — preserving `10 - 2` and
        // `(3+4i) Ohm`.
        while (CanBeCallee(callee, startsWithParen)
               && CanStartArgument(
                   callee,
                   allowNegativeArg: (!startsWithParen && callee is Identifier id && BuiltinFunctions.IsBuiltin(id.Name))
                       || lastArgWasJuxtaposition))
        {
            if (Current.Kind == TokenKind.LParen && ParenHasTopLevelComma())
            {
                foreach (var arg in ParseCallArguments())
                {
                    callee = new FunctionApplication(callee, arg, calleeSpan)
                    {
                        Span = SpanOf(callee, arg),
                    };
                }

                lastArgWasJuxtaposition = false;
                continue;
            }

            var argument = ParseArgument();
            callee = new FunctionApplication(callee, argument, calleeSpan)
            {
                Span = SpanOf(callee, argument),
            };
            lastArgWasJuxtaposition = true;
        }

        return callee;
    }

    private static bool CanBeCallee(Expr expr, bool startsWithParen) => expr switch
    {
        Identifier or FunctionApplication or ArrowLambda or FieldAccess or Indexing => true,
        IfExpr or PipelineExpr => startsWithParen,
        _ => false,
    };

    // Returns true when the parens beginning at the current unconsumed '(' contain a
    // comma at bracket depth 1 (directly inside this '(') before the matching ')'.
    // Distinguishes a call-argument list f(a, b) from a grouped expression f(a + b) or a
    // single-argument parenthesized call f(a) (neither has a top-level comma). Nested
    // parens/brackets are skipped via depth tracking, so f([1,2,3]) and f(g(1,2)) are NOT
    // mis-detected as top-level-comma calls. Mirrors the existing
    // ContainsTopLevelUnderscoreBeforeRParen depth-tracking idiom. Does NOT advance _pos;
    // _pos is positioned AT the unconsumed '(' when this is called (unlike
    // ContainsTopLevelUnderscoreBeforeRParen, which is called after the '(' is consumed).
    private bool ParenHasTopLevelComma()
    {
        var depth = 0;
        for (var i = _pos; i < _tokens.Count; i++)
        {
            var k = _tokens[i].Kind;
            if (k is TokenKind.LParen or TokenKind.LBracket or TokenKind.LBrace) depth++;
            else if (k is TokenKind.RBracket or TokenKind.RBrace) depth--;
            else if (k == TokenKind.RParen) { depth--; if (depth == 0) return false; }
            else if (k == TokenKind.Comma && depth == 1) return true;
            else if (k == TokenKind.Eof) return false;
        }

        return false;
    }

    // callargs = '(' expr { ',' expr } ')'   (spec §20: args = expr { ',' expr }).
    // Current is at the unconsumed '('; ParenHasTopLevelComma has already confirmed a
    // top-level comma is present. Each argument is a full expression (ParseExpr(0)), so
    // f(2 + 1, 4) and f(-2, 3) work without inner parens — unlike the space-separated
    // form, which needs `f (-2) 3` for a negative first argument. A trailing comma
    // (f(a, b,)) is not a valid production here: after consuming the trailing comma,
    // ParseExpr(0) is invoked on the closing ')' and the default arm of ParsePrefix's
    // switch raises "unexpected token ')'" — still Error[parse] (exit 2), just via the
    // existing generic path rather than a bespoke message.
    private ImmutableArray<Expr> ParseCallArguments()
    {
        Advance(); // consume '('
        var args = ImmutableArray.CreateBuilder<Expr>();
        args.Add(ParseExpr(0));
        while (Current.Kind == TokenKind.Comma)
        {
            Advance(); // consume ','
            args.Add(ParseExpr(0));
        }

        Expect(TokenKind.RParen, "expected ')' to close the argument list");
        return args.ToImmutable();
    }

    // Parse a single juxtaposition argument as a prefix ATOM (literal,
    // identifier, parenthesised expression, lambda, vector/matrix literal,
    // unary-prefixed value, if-expression, ...). An argument is deliberately
    // NOT a fresh greedy application chain: that is what makes `f a b` mean
    // f(a, b) — App(App(f, a), b) — rather than f(a(b)). Without this, a
    // bare-identifier argument would open its own ParseApplication loop and
    // swallow the enclosing call's remaining arguments (P1-028). Nested
    // application must be parenthesised: `f (g x)`. This is equivalent to the
    // former `ParseExpr(BindingPower.Application)` for every construct EXCEPT
    // that greedy sub-application: at floor 30, postfix indexing (26) and unit
    // attachment (24) were already suppressed, and no infix operator reaches
    // that floor (the highest, Power, is 22) — the only behavioral difference
    // is that this no longer re-enters ParseApplication's argument loop.
    private Expr ParseArgument() => ParsePrefix();

    // A token begins a function argument when it starts a prefix atom. A leading
    // '-' is special: it is treated as a negative argument only when either
    //   (a) the callee is a known builtin name (`abs -42`) — so `pi - 1` and
    //       `x - 3` stay infix subtraction (a non-builtin bare identifier never
    //       takes a leading '-' as its first argument), or
    //   (b) we are already inside an application chain — the accumulated callee is
    //       a FunctionApplication, i.e. ≥ 1 argument has already been consumed
    //       (`quadratic 1 -2 1 3` → the second arg is Negate(2)).
    // User-defined functions that need a negative first argument must parenthesise
    // it: `myabs (-7)` rather than `myabs -7`.
    //
    // Unit names (Identifiers that resolve to a known unit in the registry) are NOT
    // treated as argument starters UNLESS the name is currently bound in scope: a bound
    // name shadows a same-named unit (spec §920), so `let A = [...]; det A` treats `A`
    // as the matrix argument, not a postfix Ampere attachment (P1-032). An unbound unit
    // symbol is still left for the postfix unit-attachment path in ParseExpr, so
    // `f 5 m` parses as `(f 5) m` — after consuming `5`, the loop sees `m` (a unit, not
    // bound) and exits, leaving `m` for the ParseExpr postfix to attach to the
    // accumulated application. A bare unit identifier (`f m`, `m` unbound) is still not
    // a valid argument form; use `f (1 m)` to pass a unit-bearing value.
    private bool CanStartArgument(Expr callee, bool allowNegativeArg) => Current.Kind switch
    {
        TokenKind.Minus => allowNegativeArg,
        // A bracket literal is an argument when the callee is a known builtin
        // identifier (e.g. `transpose [1,2;3,4]`, `shape [1,2,3]`), an inline lambda
        // (`(v -> sum v) [1,2,3]`), a whitespace-separated field/index callee
        // (`r.fn [1,2,3]`), OR mid-chain in a higher-order/builtin/callable call.
        // Adjacent `v[0]` / `r.q[0, 1]` stays postfix indexing.
        TokenKind.LBracket =>
            (callee is Identifier bracketCallee && CanTakeBracketArgument(bracketCallee))
            || callee is ArrowLambda
            || (callee is FieldAccess or Indexing && HasWhitespaceBeforeCurrent(callee))
            || HeadIsHigherOrder(callee)
            || HeadIsBuiltin(callee)
            || HeadIsCallableOrUndefined(callee),
        TokenKind.Identifier =>
            _boundNames.Contains(Current.Lexeme) || _units.Resolve(Current.Lexeme) is null,
        // Inside an underscore-lambda body a bare '_' is a placeholder reference and
        // therefore a valid argument starter (`(abs _)`, `(sqrt _)` => App(fn, Identifier("_"))).
        // Outside the body it stays a parse error, handled by the Underscore case in ParsePrefix.
        TokenKind.Underscore => _inUnderscoreLambdaBody,
        // Inside a comprehension source ('for x in <SOURCE>') the 'if' keyword
        // must not be swallowed as an argument — it belongs to the filter clause.
        TokenKind.If when _inComprehensionSource => false,
        _ => Current.Kind is
            TokenKind.Integer or TokenKind.Float or TokenKind.Complex or
            TokenKind.LParen or TokenKind.LBrace or
            TokenKind.True or TokenKind.False or TokenKind.If or TokenKind.NaN or
            TokenKind.String,
    };

    // Returns true when `callee` is an application chain (or bare identifier) whose
    // head identifier is a higher-order built-in (map/filter). Lets `map (λ) [v]`
    // take the bracket literal as a second argument instead of postfix indexing.
    private static bool HeadIsHigherOrder(Expr callee)
    {
        var node = callee;
        while (node is FunctionApplication app)
        {
            node = app.Callee;
        }

        return node is Identifier id && HigherOrderFunctions.IsHigherOrder(id.Name);
    }

    // Returns true when `callee` is an application chain whose head is a known builtin.
    // This lets multi-arg builtins like `dot [v1] [v2]` and `solve A [b]` treat a
    // leading '[' as the next argument rather than postfix indexing on a partial application.
    // Only needed for the mid-chain case (when callee is a FunctionApplication, not bare
    // Identifier — the bare Identifier case is already handled in CanStartArgument).
    private static bool HeadIsBuiltin(Expr callee)
    {
        if (callee is not FunctionApplication)
        {
            return false;
        }

        var node = callee;
        while (node is FunctionApplication app)
        {
            node = app.Callee;
        }

        return node is Identifier id && BuiltinFunctions.IsBuiltin(id.Name);
    }

    // A bare callee may consume a bracket literal when it is a builtin, a known user
    // function, or currently undefined (so evaluation can produce the intended
    // unknown-function/did-you-mean error). An ordinary bound value keeps indexing.
    private bool CanTakeBracketArgument(Identifier callee) =>
        BuiltinFunctions.IsBuiltin(callee.Name)
        || (HasWhitespaceBeforeCurrent(callee)
            && (_callableNames.Contains(callee.Name) || !_boundNames.Contains(callee.Name)));

    // Mid-application equivalent of CanTakeBracketArgument, for `f x [1,2]`.
    private bool HeadIsCallableOrUndefined(Expr callee)
    {
        if (callee is not FunctionApplication)
        {
            return false;
        }

        var node = callee;
        while (node is FunctionApplication app)
        {
            node = app.Callee;
        }

        return HasWhitespaceBeforeCurrent(callee)
            && (node is not Identifier id || _callableNames.Contains(id.Name) || !_boundNames.Contains(id.Name));
    }

    // Juxtaposition application is whitespace-separated (`f [1,2]`); postfix indexing
    // is adjacent (`v[0]`). Tokens retain source columns, giving the parser a reliable
    // discriminator without guessing from the bracket's contents.
    private bool HasWhitespaceBeforeCurrent(Expr callee) =>
        callee.Span.Line == Current.Span.Line
        && Current.Span.Column > callee.Span.Column + callee.Span.Length;

    private Expr ParsePrefix()
    {
        var token = Current;
        switch (token.Kind)
        {
            case TokenKind.Minus:
                var minusSpan = token.Span;
                Advance(); // consume the '-'
                var operand = ParseExpr(BindingPower.UnaryPrefix);
                return new UnaryOp(UnaryOperator.Negate, operand, minusSpan)
                {
                    Span = SpanOf(minusSpan, operand),
                };

            case TokenKind.Bang:
                var bangSpan = token.Span;
                Advance(); // consume the '!'
                var notOperand = ParseExpr(BindingPower.UnaryPrefix);
                return new UnaryOp(UnaryOperator.Not, notOperand, bangSpan)
                {
                    Span = SpanOf(bangSpan, notOperand),
                };

            case TokenKind.If:
                return ParseIf();

            default:
                {
                    var primary = ParsePrimary();
                    while (Current.Kind == TokenKind.Dot)
                    {
                        primary = ParseFieldAccessStep(primary);
                    }

                    return primary;
                }
        }
    }

    private FieldAccess ParseFieldAccessStep(Expr target)
    {
        Advance(); // consume '.'
        if (Current.Kind != TokenKind.Identifier)
        {
            throw new CalcError(
                ErrorKind.Parse,
                Current.Span,
                "expected a field name after '.'");
        }

        var fieldToken = Advance();
        return new FieldAccess(target, fieldToken.Lexeme, fieldToken.Span)
        {
            Span = new SourceSpan(
                target.Span.Line,
                target.Span.Column,
                fieldToken.Span.Column + fieldToken.Span.Length - target.Span.Column,
                target.Span.FileName),
        };
    }

    private Expr ParsePrimary()
    {
        var token = Current;
        switch (token.Kind)
        {
            case TokenKind.Integer:
                Advance();

                // Integer tokens carry a boxed long (fits long) or a boxed decimal
                // (oversized integer, hex, or binary that overflows long). Both render
                // bare: long → integer value; decimal → integer-origin scalar.
                // Unit attachment is handled as a postfix in ParseExpr, not here.
                return token.Value switch
                {
                    long l => new NumberLiteral(
                        l,
                        IsInteger: true,
                        RawText: token.Lexeme.Contains('e', StringComparison.OrdinalIgnoreCase)
                            ? token.Lexeme
                            : null)
                    {
                        Span = token.Span,
                    },
                    decimal d => new NumberLiteral(d, IsInteger: false) { Span = token.Span },
                    _ => throw new InvalidOperationException("integer token without a numeric value"),
                };

            case TokenKind.Float:
                Advance();

                // Float tokens normally carry a boxed decimal and render with a decimal
                // point (IsFloat: true), e.g. 3.7 and 1.23e-4. An OverflowSentinel
                // payload means the lexeme was syntactically valid but beyond decimal's
                // range (e.g. 1e308): produce an overflow-flagged literal so the evaluator
                // raises ErrorKind.Overflow (exit 3) rather than a hard parse error.
                // Unit attachment is handled as a postfix in ParseExpr, not here.
                return token.Value switch
                {
                    Lexing.ScalarOverflow => new NumberLiteral(
                        decimal.Zero,
                        IsInteger: false,
                        IsFloat: true,
                        IsOverflow: true,
                        RawText: token.Lexeme)
                    {
                        Span = token.Span,
                    },
                    decimal d => new NumberLiteral(
                        d,
                        IsInteger: false,
                        IsFloat: true,
                        RawText: token.Lexeme)
                    {
                        Span = token.Span,
                    },
                    _ => throw new InvalidOperationException("float token without a numeric value"),
                };

            case TokenKind.LBracket:
                return ParseVectorLiteral();

            case TokenKind.LBrace:
                return ParseRecordLiteral();

            case TokenKind.LParen:
                {
                    var lparen = Advance(); // consume '('
                    if (LooksLikeArrowLambda())
                        return ParseArrowLambda(lparen);
                    if (ContainsTopLevelUnderscoreBeforeRParen())
                        return ParseUnderscoreLambda(lparen);
                    var inner = ParseExpr(0);
                    var close = Current;
                    Expect(TokenKind.RParen, "expected ')'");
                    return inner with { Span = BracketSpan(lparen, close) };
                }

            case TokenKind.Underscore:
                // Inside an underscore-lambda body (_inUnderscoreLambdaBody == true) every
                // '_' becomes Identifier("_") — the synthetic parameter reference used in the
                // lambda's body AST. Outside that context (e.g. bare `1 + _`) it is a parse
                // error: '_ is only valid inside a lambda expression'.
                if (!_inUnderscoreLambdaBody)
                {
                    throw new CalcError(
                        ErrorKind.Parse,
                        token.Span,
                        "'_' is only valid as a lambda placeholder inside '(_ expr)'");
                }

                Advance();
                return new Identifier(SyntheticLambdaParam) { Span = token.Span };

            case TokenKind.Identifier:
                // `withUnit` is a soft keyword (lexes as Identifier). In prefix
                // position it introduces the unit-stamping special form: arg1 is a
                // unit expression (resolved against the registry now → UnknownUnit on
                // a bad unit), arg2 is an ordinary value expression. Spec §1663-1671.
                if (token.Lexeme == WithUnitKeyword)
                {
                    return ParseWithUnit();
                }

                Advance();
                return new Identifier(token.Lexeme) { Span = token.Span };

            case TokenKind.True:
                Advance();
                return new BooleanLiteral(true) { Span = token.Span };

            case TokenKind.False:
                Advance();
                return new BooleanLiteral(false) { Span = token.Span };

            case TokenKind.NaN:
                Advance();
                return new NaNLiteral { Span = token.Span };

            case TokenKind.String:
                Advance();
                return new StringLiteral(token.Lexeme) { Span = token.Span };

            case TokenKind.Complex:
                Advance();
                return token.Value switch
                {
                    ValueTuple<decimal, decimal> parts =>
                        new ComplexLiteral(parts.Item1, parts.Item2, token.Lexeme)
                        {
                            Span = token.Span,
                        },
                    ValueTuple<decimal, decimal, bool> parts =>
                        new ComplexLiteral(
                            parts.Item1,
                            parts.Item2,
                            token.Lexeme,
                            IsOverflow: parts.Item3)
                        {
                            Span = token.Span,
                        },
                    _ => throw new InvalidOperationException(
                        "complex token without a (decimal, decimal) value"),
                };

            default:
                var message = token.Kind == TokenKind.Eof
                    ? "unexpected end of input"
                    : $"unexpected token '{token.Lexeme}'";
                throw new CalcError(ErrorKind.Parse, token.Span, message);
        }
    }

    // record = '{' [ IDENT ':' expr { ',' IDENT ':' expr } [ ',' ] ] '}'
    private Expr ParseRecordLiteral()
    {
        var openToken = Advance(); // consume '{'
        if (Current.Kind == TokenKind.RBrace)
        {
            var closeEmpty = Advance();
            return new RecordLiteral(ImmutableArray<(string Key, Expr Value, SourceSpan KeySpan)>.Empty)
            {
                Span = BracketSpan(openToken, closeEmpty),
            };
        }

        var fields = ImmutableArray.CreateBuilder<(string Key, Expr Value, SourceSpan KeySpan)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (true)
        {
            if (Current.Kind != TokenKind.Identifier)
            {
                throw new CalcError(
                    ErrorKind.Parse,
                    Current.Span,
                    "expected a field name in record literal");
            }

            var keyToken = Advance();
            if (!seen.Add(keyToken.Lexeme))
            {
                throw new CalcError(
                    ErrorKind.Parse,
                    keyToken.Span,
                    $"duplicate field '{keyToken.Lexeme}' in record literal");
            }

            Expect(TokenKind.Colon, $"expected ':' after field name '{keyToken.Lexeme}' in record literal");
            var valExpr = ParseExpr(0);
            fields.Add((keyToken.Lexeme, valExpr, keyToken.Span));

            if (Current.Kind == TokenKind.Comma)
            {
                Advance(); // consume ','
                if (Current.Kind == TokenKind.RBrace)
                {
                    break; // optional trailing comma
                }

                continue;
            }

            break;
        }

        var closeToken = Current;
        Expect(TokenKind.RBrace, "expected '}' to close record literal");
        return new RecordLiteral(fields.ToImmutable())
        {
            Span = BracketSpan(openToken, closeToken),
        };
    }

    // ifexpr = 'if' expr 'then' expr 'else' expr   (both branches mandatory, spec §9).
    // Each sub-expression is parsed at the Conditional floor so every operator in this
    // slice (L ≥ 16) binds tighter than the conditional keywords; the else-branch
    // re-enters this method for else-if chaining. A missing 'then' or 'else' is a
    // parse error.
    private Expr ParseIf()
    {
        var ifToken = Advance(); // consume 'if'
        var condition = ParseExpr(BindingPower.Conditional);
        Expect(TokenKind.Then, "expected 'then' in if expression");
        var thenBranch = ParseBranch();
        SkipNewlines(); // spec §16: a newline may separate the then-branch from 'else'
        Expect(TokenKind.Else, "expected 'else' in if expression (both branches are required)");
        var elseBranch = ParseBranch();
        return new IfExpr(condition, thenBranch, elseBranch)
        {
            Span = SpanOf(ifToken.Span, elseBranch),
        };
    }

    // Parse a then/else branch, tolerating a leading newline and an optional
    // deeper-indented single-expression block (spec §16: the branch body may sit on its
    // own line below 'then'/'else'). Mirrors ParseIndentedBody's balanced
    // Indent...Dedent discipline but for a single return expression, so the block's
    // Dedent is never left dangling for an enclosing ParseIndentedBody.
    private Expr ParseBranch()
    {
        SkipNewlines();
        if (Current.Kind == TokenKind.Indent)
        {
            Advance(); // consume Indent
            var e = ParseExpr(BindingPower.Conditional);
            SkipNewlines(); // absorb blank lines before the block-closing dedent
            Expect(TokenKind.Dedent, "expected the branch body to close (dedent)");
            return e;
        }

        return ParseExpr(BindingPower.Conditional);
    }

    // Skip a run of Newline tokens (only) at if/then/else branch boundaries. A dedicated
    // helper (not SkipSeparators) so a ';' is NOT silently absorbed inside a conditional,
    // where it would be malformed.
    private void SkipNewlines()
    {
        while (Current.Kind == TokenKind.Newline)
        {
            Advance();
        }
    }

    // vector = '[' [ expr { ',' expr } ] ']'   (spec §7, grammar §20).
    // matrix = '[' row { ';' row } ']'  where row = expr { ',' expr }.
    // A ';' inside the brackets is the ROW separator — unambiguous against the statement
    // separator ';' because it is consumed here and never reaches ParseProgram's loop.
    // No trailing comma. Empty '[]' is always an empty vector (never a 0-row matrix).
    // Comprehensions are deferred (P3-009); ranges are handled above.
    private Expr ParseVectorLiteral()
    {
        var openToken = Advance(); // consume '['

        // Empty '[]' is always an empty vector (never a matrix).
        if (Current.Kind == TokenKind.RBracket)
        {
            var closeEmpty = Current;
            Advance();
            return new VectorLiteral(ImmutableArray<Expr>.Empty)
            {
                Span = BracketSpan(openToken, closeEmpty),
            };
        }

        // Parse the first element using the Range right-binding power as a floor to
        // prevent the bare-infix '..' from being consumed inside ParseExpr before we
        // can probe for it. A range wins over a vector/matrix so we check for '..'
        // before the comma/semicolon split.
        //
        // Elements beyond the first (after ',') use ParseExpr(0) as before because
        // at that point we know we are already in a vector/matrix — any '..' would
        // be a syntax error inside a multi-element literal.
        var firstRow = ImmutableArray.CreateBuilder<Expr>();
        firstRow.Add(ParseExpr(BindingPower.Range.L + 1));

        // Range literal inside brackets: [start..end] or [start..step..end] (spec §7).
        // Checked before the comma/semicolon split so a '..' wins over vector/matrix parsing.
        if (Current.Kind == TokenKind.DotDot)
        {
            var range = ParseRangeTail(firstRow[0]);
            var closeRange = Current;
            Expect(TokenKind.RBracket, "expected ']' to close the range");
            return range with { Span = BracketSpan(openToken, closeRange) };
        }

        // Comprehension: '[' body 'for' IDENT 'in' src {',' 'for' IDENT 'in' src} ['if' pred] ']'
        // (spec §7, §11; engineering §14.3). The body expr is already parsed above.
        if (Current.Kind == TokenKind.For)
        {
            return ParseComprehension(firstRow[0], openToken);
        }

        while (Current.Kind == TokenKind.Comma)
        {
            Advance(); // consume ','
            firstRow.Add(ParseExpr(0));
        }

        // A ';' inside the brackets is a ROW separator → matrix literal. This is
        // unambiguous against the statement-separator ';' because it occurs only
        // within the matrix-literal bracket context (it is consumed here, never
        // reaching ParseProgram's statement loop).
        if (Current.Kind == TokenKind.Semicolon)
        {
            var rows = ImmutableArray.CreateBuilder<ImmutableArray<Expr>>();
            rows.Add(firstRow.ToImmutable());
            while (Current.Kind == TokenKind.Semicolon)
            {
                Advance(); // consume ';'
                var row = ImmutableArray.CreateBuilder<Expr>();
                row.Add(ParseExpr(0));
                while (Current.Kind == TokenKind.Comma)
                {
                    Advance(); // consume ','
                    row.Add(ParseExpr(0));
                }

                rows.Add(row.ToImmutable());
            }

            var closeMatrix = Current;
            Expect(TokenKind.RBracket, "expected ']' to close the matrix literal");
            return new MatrixLiteral(rows.ToImmutable())
            {
                Span = BracketSpan(openToken, closeMatrix),
            };
        }

        var closeToken = Current;
        Expect(TokenKind.RBracket, "expected ']' to close the vector literal");
        return new VectorLiteral(firstRow.ToImmutable())
        {
            Span = BracketSpan(openToken, closeToken),
        };
    }

    // comprehension = body 'for' IDENT 'in' src {',' 'for' IDENT 'in' src} ['if' pred] ']'
    // The leading body expr is already parsed; Current is the first 'for' token.
    // Each for-clause is parsed in left-to-right order; the first clause is the
    // slowest-varying outer loop. The optional filter and the body see all loop variables.
    private Comprehension ParseComprehension(Expr body, Token openToken)
    {
        var clauses = ImmutableArray.CreateBuilder<ComprehensionClause>();
        clauses.Add(ParseForClause());

        while (Current.Kind == TokenKind.Comma)
        {
            Advance(); // consume ','
            // A trailing ',' immediately before the filter clause is allowed (spec §16
            // Pythagorean-triples example): '..., if pred]'. Stop clause collection and
            // let the filter check below consume the 'if'.
            if (Current.Kind == TokenKind.If)
                break;
            if (Current.Kind != TokenKind.For)
                throw new CalcError(ErrorKind.Parse, Current.Span,
                    "expected 'for' after ',' in a comprehension",
                    hint: "each comprehension clause is 'for VAR in SOURCE'");
            clauses.Add(ParseForClause());
        }

        Expr? filter = null;
        if (Current.Kind == TokenKind.If)
        {
            Advance(); // consume 'if'
            filter = ParseExpr(0);
        }

        var close = Current;
        Expect(TokenKind.RBracket, "expected ']' to close the comprehension");
        return new Comprehension(body, clauses.ToImmutable(), filter)
        {
            Span = BracketSpan(openToken, close),
        };
    }

    // for_clause = 'for' IDENT 'in' src  — Current must be 'for'.
    // Sources parse at floor 0 so bare range expressions (1..a) bind fully.
    private ComprehensionClause ParseForClause()
    {
        Advance(); // consume 'for'

        // If a reserved keyword token sits where the variable name should be, give a
        // ReservedWord error so 'let x = [y for for in 1..5]' is correctly diagnosed.
        if (Current.Kind != TokenKind.Identifier)
        {
            if (IsReservedKeywordToken(Current.Kind))
                throw ReservedWordError(Current.Lexeme, Current.Span);
            throw new CalcError(ErrorKind.Parse, Current.Span,
                "expected a loop variable name after 'for'");
        }

        var varToken = Advance();
        ReservedWords.Validate(varToken.Lexeme, varToken.Span);
        Expect(TokenKind.In, "expected 'in' after the comprehension loop variable");

        // Source parses at floor 0: a bare range like '1..a' must be fully captured here.
        // _inComprehensionSource=true prevents 'if' from being treated as a function argument
        // so the filter clause 'if pred' is not accidentally consumed into the source expression.
        var savedSource = _inComprehensionSource;
        _inComprehensionSource = true;
        Expr source;
        try
        {
            source = ParseExpr(0);
        }
        finally
        {
            _inComprehensionSource = savedSource;
        }
        return new ComprehensionClause(varToken.Lexeme, source);
    }

    // Parse the tail of a range given its already-parsed start expression, with the
    // current token positioned at the first '..'. Produces RangeLiteral(start, step?, end):
    //   start '..' end                 → two-operand range (step defaults to 1 at eval)
    //   start '..' middle '..' end     → step range (middle is the step)
    // Each operand is parsed at the Range right-binding power so a tighter operator
    // (+, *, etc.) binds into the operand: 1..n+1 → 1..(n+1).
    private RangeLiteral ParseRangeTail(Expr start)
    {
        Advance(); // consume the first '..'
        var second = ParseExpr(BindingPower.Range.R);
        if (Current.Kind == TokenKind.DotDot)
        {
            Advance(); // consume the second '..'
            var third = ParseExpr(BindingPower.Range.R);
            return new RangeLiteral(start, second, third) { Span = SpanOf(start, third) };
        }

        return new RangeLiteral(start, null, second) { Span = SpanOf(start, second) };
    }

    // Span from an opening '[' token to a closing ']' token.
    private static SourceSpan BracketSpan(Token open, Token close) =>
        new(open.Span.Line, open.Span.Column,
            close.Span.Column + close.Span.Length - open.Span.Column, open.Span.FileName);

    // Returns true when the token stream starting at the current position matches
    // IDENT {IDENT} Arrow — i.e. the content of an open '(' is an arrow-lambda parameter
    // list followed by '->'. Used to distinguish `(x -> body)` from `(x)` or `(x + y)`.
    // Does NOT advance _pos.
    private bool LooksLikeArrowLambda()
    {
        var i = _pos;
        if (_tokens[i].Kind != TokenKind.Identifier) return false;
        while (i < _tokens.Count && _tokens[i].Kind == TokenKind.Identifier) i++;
        return i < _tokens.Count && _tokens[i].Kind == TokenKind.Arrow;
    }

    // Returns true when the open-paren content contains a top-level Underscore token before
    // the matching RParen. Tracks bracket depth so nested parens and brackets don't count.
    // Used to distinguish `(_ * 2)` (underscore lambda) from `(x + y)` (grouped expression).
    // Does NOT advance _pos.
    private bool ContainsTopLevelUnderscoreBeforeRParen()
    {
        var depth = 0;
        for (var i = _pos; i < _tokens.Count; i++)
        {
            var k = _tokens[i].Kind;
            if (k is TokenKind.LParen or TokenKind.LBracket or TokenKind.LBrace) depth++;
            else if (k is TokenKind.RBracket or TokenKind.RBrace) depth--;
            else if (k == TokenKind.RParen) { if (depth == 0) return false; depth--; }
            else if (k == TokenKind.Underscore && depth == 0) return true;
            else if (k == TokenKind.Eof) return false;
        }

        return false;
    }

    // Parses '(' already consumed: IDENT {IDENT} '->' expr ')'.
    // All parameters are validated with ReservedWords.Validate so reserved words cannot
    // appear as lambda params. The body is parsed at precedence 0 so '->' binds the entire
    // remaining expression (behavior 4: `x -> x * 2 + 1` parses as `x -> (x * 2 + 1)`).
    private Expr ParseArrowLambda(Token lparen)
    {
        var paramNames = ImmutableArray.CreateBuilder<string>();
        while (Current.Kind == TokenKind.Identifier)
        {
            var p = Advance();
            ReservedWords.Validate(p.Lexeme, p.Span);
            paramNames.Add(p.Lexeme);
        }

        Expect(TokenKind.Arrow, "expected '->' in lambda");
        var savedScope = PushScope(paramNames); // params shadow same-named units (spec §920)
        Expr body;
        try
        {
            body = ParseExpr(0);   // arrow binds the entire body
        }
        finally
        {
            PopScope(savedScope);
        }

        var close = Current;
        Expect(TokenKind.RParen, "expected ')' to close the lambda");
        return new ArrowLambda(paramNames.ToImmutable(), body)
        {
            Span = BracketSpan(lparen, close),
        };
    }

    // Parses '(' already consumed: body-expr-containing-underscores ')'.
    // All '_' tokens in the body become Identifier("_") via the Underscore prefix case
    // (guarded by _inUnderscoreLambdaBody = true). Desugars to ArrowLambda with a single
    // synthetic "_" parameter (behavior 6, 7).
    private Expr ParseUnderscoreLambda(Token lparen)
    {
        var saved = _inUnderscoreLambdaBody;
        _inUnderscoreLambdaBody = true;
        try
        {
            var body = ParseExpr(0);
            var close = Current;
            Expect(TokenKind.RParen, "expected ')' to close the lambda");
            return new ArrowLambda(ImmutableArray.Create(SyntheticLambdaParam), body)
            {
                Span = BracketSpan(lparen, close),
            };
        }
        finally
        {
            _inUnderscoreLambdaBody = saved;
        }
    }

    private (int L, int R, BinaryOperator Op)? PeekInfix() => Current.Kind switch
    {
        TokenKind.Plus => (BindingPower.Additive.L, BindingPower.Additive.R, BinaryOperator.Add),
        TokenKind.Minus => (BindingPower.Additive.L, BindingPower.Additive.R, BinaryOperator.Sub),
        TokenKind.Star => (BindingPower.Multiplicative.L, BindingPower.Multiplicative.R, BinaryOperator.Mul),
        TokenKind.Slash => (BindingPower.Multiplicative.L, BindingPower.Multiplicative.R, BinaryOperator.Div),
        TokenKind.Percent => (BindingPower.Multiplicative.L, BindingPower.Multiplicative.R, BinaryOperator.Mod),
        TokenKind.Caret => (BindingPower.Power.L, BindingPower.Power.R, BinaryOperator.Pow),
        TokenKind.Less => (BindingPower.Comparison.L, BindingPower.Comparison.R, BinaryOperator.Lt),
        TokenKind.LessEqual => (BindingPower.Comparison.L, BindingPower.Comparison.R, BinaryOperator.Le),
        TokenKind.Greater => (BindingPower.Comparison.L, BindingPower.Comparison.R, BinaryOperator.Gt),
        TokenKind.GreaterEqual => (BindingPower.Comparison.L, BindingPower.Comparison.R, BinaryOperator.Ge),
        TokenKind.EqualEqual => (BindingPower.Equality.L, BindingPower.Equality.R, BinaryOperator.Eq),
        TokenKind.BangEqual => (BindingPower.Equality.L, BindingPower.Equality.R, BinaryOperator.Ne),
        TokenKind.AmpAmp => (BindingPower.And.L, BindingPower.And.R, BinaryOperator.And),
        TokenKind.PipePipe => (BindingPower.Or.L, BindingPower.Or.R, BinaryOperator.Or),
        TokenKind.DotStar => (BindingPower.Multiplicative.L, BindingPower.Multiplicative.R, BinaryOperator.DotMul),
        TokenKind.DotSlash => (BindingPower.Multiplicative.L, BindingPower.Multiplicative.R, BinaryOperator.DotDiv),
        TokenKind.DotPlus => (BindingPower.Additive.L, BindingPower.Additive.R, BinaryOperator.DotAdd),
        TokenKind.DotMinus => (BindingPower.Additive.L, BindingPower.Additive.R, BinaryOperator.DotSub),
        TokenKind.DotCaret => (BindingPower.Power.L, BindingPower.Power.R, BinaryOperator.DotPow),
        TokenKind.PlusMinus => (BindingPower.PlusMinus.L, BindingPower.PlusMinus.R, BinaryOperator.PlusMinus),
        _ => null,
    };

    // The reserved keyword *tokens* that the lexer produces (as opposed to soft
    // keywords that lex as identifiers). Used to give a reserved-word error where a
    // name is expected. 'let' itself is excluded: a nested 'let' starts a body
    // statement, not a name in this position.
    private static bool IsReservedKeywordToken(TokenKind kind) => kind switch
    {
        TokenKind.If or TokenKind.Then or TokenKind.Else or
        TokenKind.True or TokenKind.False or TokenKind.NaN or
        TokenKind.For or TokenKind.In => true,
        _ => false,
    };

    private static CalcError ReservedWordError(string lexeme, SourceSpan span) =>
        new(ErrorKind.ReservedWord, span,
            $"'{lexeme}' is a reserved keyword and cannot be used as an identifier",
            hint: $"'{lexeme}' is a keyword; choose a different name");

    // UnitExpr ← UnitAtom (('*' | '/') UnitAtom)*   (engineering §6.3)
    // The verbatim unit text is reconstructed from factors for the DisplayName
    // (e.g. "m", "m/s^2", "km/h") since the lexer discards whitespace and
    // the unit expression contains no spaces.
    //
    // Lookahead guard: a '*' or '/' is consumed as a unit separator ONLY when the
    // token immediately following it is an Identifier (a potential unit name). When
    // the next token is a number, expression start, or EOF, the '*'/'/' belongs to
    // the arithmetic infix layer and must not be consumed here. This prevents
    // "5 m * 3" from being parsed as a unit expression and failing with
    // "expected a unit name" at '3' (review finding #2).

    /// <summary>
    /// Parses a single standalone unit expression (e.g. "m/s^2") from the token stream
    /// and requires EOF afterwards. Used by callers (data import) that need the same
    /// unit-resolution path that backs <c>withUnit</c> without a surrounding expression.
    /// </summary>
    /// <returns>The parsed <see cref="UnitExpr"/>.</returns>
    /// <exception cref="CalcError">
    /// <see cref="ErrorKind.UnknownUnit"/> (unregistered atom) or
    /// <see cref="ErrorKind.Parse"/> (malformed unit or trailing input).
    /// </exception>
    public UnitExpr ParseUnitExpression()
    {
        var expr = ParseUnitExpr();
        if (Current.Kind != TokenKind.Eof)
        {
            throw new CalcError(ErrorKind.Parse, Current.Span, "unexpected trailing input after unit");
        }

        return expr;
    }

    private UnitExpr ParseUnitExpr(bool allowValueBreak = false)
    {
        var factors = ImmutableArray.CreateBuilder<UnitFactor>();
        var displayBuilder = new StringBuilder();
        var startSpan = Current.Span;

        var endSpan = ParseUnitFactor(sign: 1, displayBuilder, factors, allowValueBreak);
        while (AtUnitSeparator(allowValueBreak))
        {
            var isStar = Current.Kind == TokenKind.Star;
            displayBuilder.Append(isStar ? '*' : '/');
            var sign = isStar ? 1 : -1;
            Advance();
            endSpan = ParseUnitFactor(sign, displayBuilder, factors, allowValueBreak);
        }

        var displayName = displayBuilder.ToString();
        return new UnitExpr(factors.ToImmutable(), displayName)
        {
            Span = new SourceSpan(startSpan.Line, startSpan.Column,
                endSpan.Column + endSpan.Length - startSpan.Column,
                startSpan.FileName)
        };
    }

    // UnitFactor ← UnitAtom | '(' UnitExpr ')'   (spec §20 unit_factor, P2-016).
    // UnitExpr.Factors has no nested-group shape — BuildUnitDimension/ComputeUnitDefinitionDimension
    // only ever fold a FLAT factor list — so a parenthesized group's inner factors are folded
    // into the SAME 'factors' builder, with the outer 'sign' distributed into every inner
    // factor's exponent: '/(mol*K)' contributes mol^-1 and K^-1 (division distributes over a
    // product), and '/(a/b)' contributes a^-1 and b^+1 (division distributes over a division
    // by flipping the inner sign) — matching how 'x/(a/b) = x*b/a' would fold if spelled out
    // as 'x/a*b'. Returns the span of the last token actually consumed (either the atom's own
    // span, or — for a group — the closing ')' token's span), so the caller's overall
    // UnitExpr.Span correctly extends past a trailing ')' instead of stopping at the last atom.
    private SourceSpan ParseUnitFactor(
        int sign, StringBuilder displayBuilder, ImmutableArray<UnitFactor>.Builder factors, bool allowValueBreak)
    {
        if (Current.Kind != TokenKind.LParen)
        {
            var atom = ParseUnitAtom(sign, displayBuilder);
            factors.Add(atom);
            return atom.Span;
        }

        Advance(); // consume '('
        displayBuilder.Append('(');
        ParseUnitFactor(sign, displayBuilder, factors, allowValueBreak: false);
        while (AtUnitSeparator(allowValueBreak: false))
        {
            var isStar = Current.Kind == TokenKind.Star;
            displayBuilder.Append(isStar ? '*' : '/');
            var innerSign = isStar ? sign : -sign;
            Advance();
            ParseUnitFactor(innerSign, displayBuilder, factors, allowValueBreak: false);
        }

        var closeToken = Current;
        Expect(TokenKind.RParen, "expected ')' to close unit group");
        displayBuilder.Append(')');
        return closeToken.Span;
    }

    // True when Current is a unit-expression separator ('*' or '/') that continues the
    // CURRENT unit expression, rather than starting an unrelated arithmetic operation or a
    // parenthesized VALUE group. In explicit unit contexts (`=> km/h`, `withUnit`, `unit =`),
    // allowValueBreak is false so shadowed unit names like `h` still parse as units. In
    // postfix attachment (`9.8 m/s^2 * t^2`, `100 N/m * x`, `10 m * pi`), allowValueBreak is
    // true so `* <boundVar/constant/func>` breaks out of the unit into value arithmetic while
    // compact compound units like `10 km/h` (no whitespace around `/`) still parse as units.
    private bool AtUnitSeparator(bool allowValueBreak)
    {
        if (Current.Kind is not (TokenKind.Star or TokenKind.Slash))
        {
            return false;
        }

        if (TokenKindAt(1) == TokenKind.Identifier)
        {
            if (!allowValueBreak)
            {
                return true;
            }

            var next = TokenAt(1);
            var hasSpace = HasWhitespaceBetween(Current, next)
                || (_pos > 0 && HasWhitespaceBetween(_tokens[_pos - 1], Current));
            return IsUnitAtomCandidate(next.Lexeme, hasSpace);
        }

        if (TokenKindAt(1) == TokenKind.LParen && TokenKindAt(2) == TokenKind.Identifier)
        {
            if (!allowValueBreak)
            {
                return true;
            }

            var inner = TokenAt(2);
            return IsUnitAtomCandidate(inner.Lexeme, hasSpaceAroundOperator: true)
                && TokenKindAt(3) is TokenKind.Star or TokenKind.Slash or TokenKind.Caret or TokenKind.RParen;
        }

        return false;
    }

    private bool IsUnitAtomCandidate(string name, bool hasSpaceAroundOperator)
    {
        if (Constants.Lookup(name) is not null
            || BuiltinFunctions.IsBuiltin(name)
            || HigherOrderFunctions.IsHigherOrder(name))
        {
            return false;
        }

        if (_boundNames.Contains(name))
        {
            // A bound variable that is NOT a known unit (e.g. t, x, y, p) always breaks into
            // value arithmetic; a bound variable that ALSO names a unit (e.g. h, s, m) breaks
            // when spaced (`10 km / h`), while compact `10 km/h` remains a compound unit.
            return !hasSpaceAroundOperator && _units.Resolve(name) is not null;
        }

        return true;
    }

    private static bool HasWhitespaceBetween(Token left, Token right) =>
        left.Span.Line != right.Span.Line
        || right.Span.Column > left.Span.Column + left.Span.Length;

    // UnitAtom ← UNIT_IDENT ('^' INTEGER)?    Resolves the name against the registry NOW,
    // so an unknown unit fails at parse time with the atom's column (behavior 5).
    private UnitFactor ParseUnitAtom(int sign, StringBuilder displayBuilder)
    {
        if (Current.Kind != TokenKind.Identifier)
        {
            throw new CalcError(ErrorKind.Parse, Current.Span, "expected a unit name");
        }

        var nameToken = Advance();
        var name = nameToken.Lexeme;
        displayBuilder.Append(name);

        if (_units.Resolve(name) is null)
        {
            var best = StringDistance.Suggest(name, _units.Names);
            // DYM moves into the message per spec §13 inline form (P5-002).
            var message = best is null
                ? $"unknown unit '{name}'"
                : $"unknown unit '{name}'; did you mean '{best}'?";
            throw new CalcError(ErrorKind.UnknownUnit, nameToken.Span, message, suggestion: best);
        }

        var exponent = sign;
        var factorEnd = nameToken.Span;
        if (Current.Kind == TokenKind.Caret)
        {
            Advance();
            if (Current.Kind != TokenKind.Integer || Current.Value is not long e)
            {
                throw new CalcError(ErrorKind.Parse, Current.Span, "expected an integer unit exponent");
            }

            var expToken = Advance();
            factorEnd = expToken.Span;

            // Guard: unit exponents must be in [1, 20]. The upper bound is a conservative
            // practical ceiling (SI physics uses at most 3–4); this prevents:
            //   • silent int wrap for e > int.MaxValue (e.g. 2^31 → int.MinValue)
            //   • silent wrong dimension for e = 2^32 (wraps to 0, produces dimensionless)
            //   • Math.Abs(int.MinValue) OverflowException surfacing as Error[runtime]
            // Zero is excluded because a unit raised to power 0 is dimensionless (write
            // the number without a unit instead). Use '/' notation for reciprocal units.
            if (e < 1 || e > 20)
            {
                throw new CalcError(
                    ErrorKind.Parse, expToken.Span,
                    $"unit exponent must be between 1 and 20, got {e}");
            }

            exponent = sign * (int)e;
            displayBuilder.Append('^');
            displayBuilder.Append(e);
        }

        return new UnitFactor(name, exponent, nameToken.Span with { Length = factorEnd.Column + factorEnd.Length - nameToken.Span.Column });
    }

    // Returns the kind of the token 'offset' positions ahead of Current without advancing.
    // A 1-ahead lookahead distinguishes a unit-separator '*'/'/' (followed by a unit
    // Identifier or a unit GROUP '(') from an arithmetic one (followed by a number or a
    // value-expression '('); a 2-ahead lookahead then tells a parenthesized UNIT group
    // ('/(mol*K)', first inner token an Identifier) from a parenthesized VALUE group
    // ('/(2 s)', first inner token a Number) — unit names never start with a numeric
    // coefficient, so this lookahead is unambiguous.
    private TokenKind TokenKindAt(int offset) =>
        _pos + offset < _tokens.Count ? _tokens[_pos + offset].Kind : TokenKind.Eof;

    private Token TokenAt(int offset) =>
        _pos + offset < _tokens.Count ? _tokens[_pos + offset] : _tokens[^1];

    private Token Advance() => _tokens[_pos++];

    private void Expect(TokenKind kind, string message)
    {
        if (Current.Kind != kind)
        {
            throw new CalcError(ErrorKind.Parse, Current.Span, message);
        }

        Advance();
    }

    // The span from the start of the left operand to the end of the right one.
    private static SourceSpan SpanOf(Expr left, Expr right)
    {
        var start = left.Span;
        var end = right.Span;
        var length = end.Column + end.Length - start.Column;
        return new SourceSpan(start.Line, start.Column, length, start.FileName);
    }

    // Span from an operator's source span to the end of its operand (used for
    // prefix/unary nodes whose left boundary is the operator, not a sub-expression).
    private static SourceSpan SpanOf(SourceSpan start, Expr operand)
    {
        var end = operand.Span;
        var length = end.Column + end.Length - start.Column;
        return new SourceSpan(start.Line, start.Column, length, start.FileName);
    }
}
