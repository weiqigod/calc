using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Calc.Core.Ast;

namespace Calc.Core.Presentation;

/// <summary>
/// Pure, zero-I/O, NativeAOT-safe formatter that converts <see cref="Expr"/> AST nodes
/// and physical unit expressions into semantic HTML5 MathML (<c>&lt;math&gt;</c>) and
/// clean LaTeX strings.
/// </summary>
public static class MathFormatter
{
    private const string MathMlNs = "http://www.w3.org/1998/Math/MathML";

    private static readonly Dictionary<string, (string MathMl, string Latex)> GreekAndMathSymbols =
        new(StringComparer.Ordinal)
        {
            ["alpha"] = ("&#x3B1;", @"\alpha"),
            ["beta"] = ("&#x3B2;", @"\beta"),
            ["gamma"] = ("&#x3B3;", @"\gamma"),
            ["delta"] = ("&#x3B4;", @"\delta"),
            ["epsilon"] = ("&#x3B5;", @"\varepsilon"),
            ["zeta"] = ("&#x3B6;", @"\zeta"),
            ["eta"] = ("&#x3B7;", @"\eta"),
            ["theta"] = ("&#x3B8;", @"\theta"),
            ["iota"] = ("&#x3B9;", @"\iota"),
            ["kappa"] = ("&#x3BA;", @"\kappa"),
            ["lambda"] = ("&#x3BB;", @"\lambda"),
            ["mu"] = ("&#x3BC;", @"\mu"),
            ["nu"] = ("&#x3BD;", @"\nu"),
            ["xi"] = ("&#x3BE;", @"\xi"),
            ["pi"] = ("&#x3C0;", @"\pi"),
            ["rho"] = ("&#x3C1;", @"\rho"),
            ["sigma"] = ("&#x3C3;", @"\sigma"),
            ["tau"] = ("&#x3C4;", @"\tau"),
            ["upsilon"] = ("&#x3C5;", @"\upsilon"),
            ["phi"] = ("&#x3C6;", @"\varphi"),
            ["chi"] = ("&#x3C7;", @"\chi"),
            ["psi"] = ("&#x3C8;", @"\psi"),
            ["omega"] = ("&#x3C9;", @"\omega"),
            ["Gamma"] = ("&#x393;", @"\Gamma"),
            ["Delta"] = ("&#x394;", @"\Delta"),
            ["Theta"] = ("&#x398;", @"\Theta"),
            ["Lambda"] = ("&#x39B;", @"\Lambda"),
            ["Xi"] = ("&#x39E;", @"\Xi"),
            ["Pi"] = ("&#x3A0;", @"\Pi"),
            ["Sigma"] = ("&#x3A3;", @"\Sigma"),
            ["Phi"] = ("&#x3A6;", @"\Phi"),
            ["Psi"] = ("&#x3A8;", @"\Psi"),
            ["Omega"] = ("&#x3A9;", @"\Omega"),
            ["inf"] = ("&#x221E;", @"\infty"),
            ["infinity"] = ("&#x221E;", @"\infty"),
        };

    private static readonly Dictionary<string, (string MathMl, string Latex)> PhysConstants =
        new(StringComparer.Ordinal)
        {
            ["hbar"] = ("<mi>&#x210F;</mi>", @"\hbar"),
            ["kB"] = ("<msub><mi>k</mi><mi>B</mi></msub>", "k_{B}"),
            ["NA"] = ("<msub><mi>N</mi><mi>A</mi></msub>", "N_{A}"),
            ["g0"] = ("<msub><mi>g</mi><mn>0</mn></msub>", "g_{0}"),
            ["qe"] = ("<msub><mi>q</mi><mi>e</mi></msub>", "q_{e}"),
            ["me"] = ("<msub><mi>m</mi><mi>e</mi></msub>", "m_{e}"),
            ["mp"] = ("<msub><mi>m</mi><mi>p</mi></msub>", "m_{p}"),
            ["eps0"] = ("<msub><mi>&#x3B5;</mi><mn>0</mn></msub>", @"\varepsilon_{0}"),
            ["mu0"] = ("<msub><mi>&#x3BC;</mi><mn>0</mn></msub>", @"\mu_{0}"),
            ["sigma"] = ("<mi>&#x3C3;</mi>", @"\sigma"),
            ["c"] = ("<mi>c</mi>", "c"),
            ["h"] = ("<mi>h</mi>", "h"),
            ["R"] = ("<mi>R</mi>", "R"),
            ["G"] = ("<mi>G</mi>", "G"),
        };

    private static readonly Dictionary<string, string> StandardLatexFunctions =
        new(StringComparer.Ordinal)
        {
            ["sin"] = @"\sin",
            ["cos"] = @"\cos",
            ["tan"] = @"\tan",
            ["asin"] = @"\arcsin",
            ["acos"] = @"\arccos",
            ["atan"] = @"\arctan",
            ["atan2"] = @"\operatorname{atan2}",
            ["sinh"] = @"\sinh",
            ["cosh"] = @"\cosh",
            ["tanh"] = @"\tanh",
            ["asinh"] = @"\operatorname{asinh}",
            ["acosh"] = @"\operatorname{acosh}",
            ["atanh"] = @"\operatorname{atanh}",
            ["ln"] = @"\ln",
            ["log"] = @"\log",
            ["log2"] = @"\log_2",
            ["log10"] = @"\log_{10}",
            ["exp"] = @"\exp",
            ["min"] = @"\min",
            ["max"] = @"\max",
            ["det"] = @"\det",
            ["gcd"] = @"\gcd",
            ["lcm"] = @"\operatorname{lcm}",
            ["arg"] = @"\arg",
        };

    /// <summary>
    /// Renders <paramref name="expr"/> as an inline HTML5 MathML <c>&lt;math&gt;</c> element.
    /// </summary>
    /// <param name="expr">The expression AST node to render.</param>
    /// <returns>An HTML5 MathML string.</returns>
    public static string ToMathMl(Expr expr) => ToMathMl(expr, displayBlock: false);

    /// <summary>
    /// Renders <paramref name="expr"/> as an HTML5 MathML <c>&lt;math&gt;</c> element.
    /// </summary>
    /// <param name="expr">The expression AST node to render.</param>
    /// <param name="displayBlock">When <see langword="true"/>, emits <c>display="block"</c>; otherwise <c>display="inline"</c>.</param>
    /// <returns>An HTML5 MathML string.</returns>
    public static string ToMathMl(Expr expr, bool displayBlock)
    {
        ArgumentNullException.ThrowIfNull(expr);
        var mode = displayBlock ? "block" : "inline";
        var sb = new StringBuilder(128);
        sb.Append("<math xmlns=\"").Append(MathMlNs).Append("\" display=\"").Append(mode).Append("\">");
        WriteMathMl(sb, expr);
        sb.Append("</math>");
        return sb.ToString();
    }

    /// <summary>
    /// Renders <paramref name="expr"/> as a clean LaTeX math string without outer <c>$</c> delimiters.
    /// </summary>
    /// <param name="expr">The expression AST node to render.</param>
    /// <returns>A LaTeX math string.</returns>
    public static string ToLatex(Expr expr)
    {
        ArgumentNullException.ThrowIfNull(expr);
        var sb = new StringBuilder(128);
        WriteLatex(sb, expr);
        return sb.ToString();
    }

    /// <summary>
    /// Renders a parsed <see cref="UnitExpr"/> as upright Roman MathML with real superscripts.
    /// </summary>
    /// <param name="unit">The parsed unit expression.</param>
    /// <returns>A MathML fragment (without outer <c>&lt;math&gt;</c> wrapper).</returns>
    public static string FormatUnitMathMl(UnitExpr unit)
    {
        ArgumentNullException.ThrowIfNull(unit);
        if (unit.Factors.IsEmpty)
        {
            return FormatUnitMathMl(unit.DisplayName);
        }

        var sb = new StringBuilder(64);
        WriteUnitFactorsMathMl(sb, unit.Factors);
        return sb.ToString();
    }

    /// <summary>
    /// Renders a unit display string (e.g. <c>"m/s^2"</c>, <c>"kg*m/s^2"</c>) as upright Roman MathML
    /// with real superscripts.
    /// </summary>
    /// <param name="displayName">The unit display string.</param>
    /// <returns>A MathML fragment (without outer <c>&lt;math&gt;</c> wrapper).</returns>
    public static string FormatUnitMathMl(string displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return string.Empty;
        }

        var tokens = ParseUnitDisplayTokens(displayName);
        if (tokens.Count == 0)
        {
            return $"<mtext>{EscapeHtml(displayName)}</mtext>";
        }

        var sb = new StringBuilder(64);
        if (tokens.Count > 1)
        {
            sb.Append("<mrow>");
        }

        for (var i = 0; i < tokens.Count; i++)
        {
            var (op, name, exp) = tokens[i];
            if (i > 0 && op != '\0')
            {
                sb.Append(op == '/' ? "<mo>/</mo>" : "<mo>&#xB7;</mo>");
            }

            WriteUnitAtomMathMl(sb, name, exp);
        }

        if (tokens.Count > 1)
        {
            sb.Append("</mrow>");
        }

        return sb.ToString();
    }

    /// <summary>
    /// Renders a parsed <see cref="UnitExpr"/> as upright LaTeX (<c>\mathrm{...}</c>) with superscripts.
    /// </summary>
    /// <param name="unit">The parsed unit expression.</param>
    /// <returns>A LaTeX unit string.</returns>
    public static string FormatUnitLatex(UnitExpr unit)
    {
        ArgumentNullException.ThrowIfNull(unit);
        if (unit.Factors.IsEmpty)
        {
            return FormatUnitLatex(unit.DisplayName);
        }

        var sb = new StringBuilder(64);
        WriteUnitFactorsLatex(sb, unit.Factors);
        return sb.ToString();
    }

    /// <summary>
    /// Renders a unit display string (e.g. <c>"m/s^2"</c>, <c>"kg*m/s^2"</c>) as upright LaTeX
    /// (<c>\mathrm{...}</c>) with superscripts.
    /// </summary>
    /// <param name="displayName">The unit display string.</param>
    /// <returns>A LaTeX unit string.</returns>
    public static string FormatUnitLatex(string displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return string.Empty;
        }

        var tokens = ParseUnitDisplayTokens(displayName);
        if (tokens.Count == 0)
        {
            return $@"\mathrm{{{EscapeLatexText(displayName)}}}";
        }

        var sb = new StringBuilder(64);
        for (var i = 0; i < tokens.Count; i++)
        {
            var (op, name, exp) = tokens[i];
            if (i > 0 && op != '\0')
            {
                sb.Append(op == '/' ? "/" : @"\cdot");
            }

            WriteUnitAtomLatex(sb, name, exp);
        }

        return sb.ToString();
    }

    /// <summary>
    /// Renders a small formatted matrix as a bracketed HTML5 MathML <c>&lt;math&gt;</c> table.
    /// </summary>
    /// <param name="cells">Row-major formatted cell strings.</param>
    /// <param name="unit">Optional shared unit displayed after the closing bracket.</param>
    /// <returns>An HTML5 MathML string.</returns>
    public static string FormatMatrixMathMl(
        ImmutableArray<ImmutableArray<string>> cells,
        string? unit = null)
    {
        var sb = new StringBuilder(256);
        sb.Append("<math xmlns=\"").Append(MathMlNs).Append("\" display=\"block\"><mrow><mo>[</mo><mtable>");
        foreach (var row in cells)
        {
            sb.Append("<mtr>");
            foreach (var cell in row)
            {
                sb.Append("<mtd><mn>").Append(EscapeHtml(cell)).Append("</mn></mtd>");
            }

            sb.Append("</mtr>");
        }

        sb.Append("</mtable><mo>]</mo>");
        if (!string.IsNullOrWhiteSpace(unit))
        {
            sb.Append("<mspace width=\"0.25em\"/>").Append(FormatUnitMathMl(unit));
        }

        sb.Append("</mrow></math>");
        return sb.ToString();
    }

    // -------------------------------------------------------------------------
    // MathML Writer
    // -------------------------------------------------------------------------

    private static void WriteMathMl(StringBuilder sb, Expr expr)
    {
        switch (expr)
        {
            case NumberLiteral num:
                WriteNumberMathMl(sb, num);
                break;

            case ComplexLiteral cx:
                WriteComplexMathMl(sb, cx);
                break;

            case StringLiteral str:
                sb.Append("<mtext>&quot;").Append(EscapeHtml(str.Value)).Append("&quot;</mtext>");
                break;

            case BooleanLiteral b:
                sb.Append("<mtext>").Append(b.Value ? "true" : "false").Append("</mtext>");
                break;

            case NaNLiteral:
                sb.Append("<mtext>NaN</mtext>");
                break;

            case Identifier id:
                WriteIdentifierMathMl(sb, id.Name);
                break;

            case FieldAccess fa:
                WriteFieldAccessMathMl(sb, fa);
                break;

            case UnaryOp u:
                WriteUnaryMathMl(sb, u);
                break;

            case BinaryOp b:
                WriteBinaryMathMl(sb, b);
                break;

            case UnitAttachment ua:
                WriteUnitAttachmentMathMl(sb, ua);
                break;

            case UnitConversion uc:
                sb.Append("<mrow>");
                WriteMathMlWithParensIfNeeded(sb, uc.Value, GetPrecedence(uc), isRight: false);
                sb.Append("<mo>&#x21D2;</mo>");
                sb.Append(FormatUnitMathMl(uc.TargetUnit));
                sb.Append("</mrow>");
                break;

            case WithUnit wu:
                sb.Append("<mrow><mi mathvariant=\"normal\">withUnit</mi><mo>(</mo>")
                  .Append(FormatUnitMathMl(wu.Unit))
                  .Append("<mo>,</mo>");
                WriteMathMl(sb, wu.Value);
                sb.Append("<mo>)</mo></mrow>");
                break;

            case UnitExpr ue:
                sb.Append(FormatUnitMathMl(ue));
                break;

            case FunctionApplication app:
                WriteApplicationMathMl(sb, app);
                break;

            case PipelineExpr pipe:
                sb.Append("<mrow>");
                WriteMathMlWithParensIfNeeded(sb, pipe.Left, GetPrecedence(pipe), isRight: false);
                sb.Append("<mo>&#x25B7;</mo>");
                WriteMathMlWithParensIfNeeded(sb, pipe.Right, GetPrecedence(pipe), isRight: true);
                sb.Append("</mrow>");
                break;

            case VectorLiteral vec:
                sb.Append("<mrow><mo>[</mo>");
                for (var i = 0; i < vec.Elements.Length; i++)
                {
                    if (i > 0) sb.Append("<mo>,</mo>");
                    WriteMathMl(sb, vec.Elements[i]);
                }

                sb.Append("<mo>]</mo></mrow>");
                break;

            case MatrixLiteral mat:
                sb.Append("<mrow><mo>[</mo><mtable>");
                foreach (var row in mat.RowsExprs)
                {
                    sb.Append("<mtr>");
                    foreach (var cell in row)
                    {
                        sb.Append("<mtd>");
                        WriteMathMl(sb, cell);
                        sb.Append("</mtd>");
                    }

                    sb.Append("</mtr>");
                }

                sb.Append("</mtable><mo>]</mo></mrow>");
                break;

            case RecordLiteral rec:
                sb.Append("<mrow><mo>{</mo>");
                for (var i = 0; i < rec.Fields.Length; i++)
                {
                    if (i > 0) sb.Append("<mo>,</mo>");
                    var (key, val, _) = rec.Fields[i];
                    sb.Append("<mi>").Append(EscapeHtml(key)).Append("</mi><mo>:</mo>");
                    WriteMathMl(sb, val);
                }

                sb.Append("<mo>}</mo></mrow>");
                break;

            case Indexing idx:
                sb.Append("<mrow>");
                WriteMathMlWithParensIfNeeded(sb, idx.Collection, 30, isRight: false);
                sb.Append("<mo>[</mo>");
                WriteMathMl(sb, idx.Index);
                if (idx.SecondIndex is not null)
                {
                    sb.Append("<mo>,</mo>");
                    WriteMathMl(sb, idx.SecondIndex);
                }

                sb.Append("<mo>]</mo></mrow>");
                break;

            case RangeLiteral range:
                sb.Append("<mrow>");
                WriteMathMl(sb, range.Start);
                sb.Append("<mo>..</mo>");
                if (range.Step is not null)
                {
                    WriteMathMl(sb, range.Step);
                    sb.Append("<mo>..</mo>");
                }

                WriteMathMl(sb, range.End);
                sb.Append("</mrow>");
                break;

            case IfExpr cond:
                sb.Append("<mrow><mtext>if&#xA0;</mtext>");
                WriteMathMl(sb, cond.Condition);
                sb.Append("<mtext>&#xA0;then&#xA0;</mtext>");
                WriteMathMl(sb, cond.Then);
                sb.Append("<mtext>&#xA0;else&#xA0;</mtext>");
                WriteMathMl(sb, cond.Else);
                sb.Append("</mrow>");
                break;

            case ArrowLambda lam:
                sb.Append("<mrow>");
                if (lam.Params.Length == 1)
                {
                    WriteIdentifierMathMl(sb, lam.Params[0]);
                }
                else
                {
                    sb.Append("<mo>(</mo>");
                    for (var i = 0; i < lam.Params.Length; i++)
                    {
                        if (i > 0) sb.Append("<mo>,</mo>");
                        WriteIdentifierMathMl(sb, lam.Params[i]);
                    }

                    sb.Append("<mo>)</mo>");
                }

                sb.Append("<mo>&#x21A6;</mo>");
                WriteMathMl(sb, lam.Body);
                sb.Append("</mrow>");
                break;

            case Comprehension comp:
                sb.Append("<mrow><mo>[</mo>");
                WriteMathMl(sb, comp.Body);
                for (var i = 0; i < comp.Clauses.Length; i++)
                {
                    var clause = comp.Clauses[i];
                    sb.Append(i == 0 ? "<mtext>&#xA0;for&#xA0;</mtext>" : "<mo>,</mo><mtext>&#xA0;for&#xA0;</mtext>");
                    WriteIdentifierMathMl(sb, clause.Variable);
                    sb.Append("<mo>&#x2208;</mo>");
                    WriteMathMl(sb, clause.Source);
                }

                if (comp.Filter is not null)
                {
                    sb.Append("<mtext>&#xA0;if&#xA0;</mtext>");
                    WriteMathMl(sb, comp.Filter);
                }

                sb.Append("<mo>]</mo></mrow>");
                break;

            case LetBinding letB:
                sb.Append("<mrow>");
                WriteIdentifierMathMl(sb, letB.Name);
                sb.Append("<mo>=</mo>");
                WriteMathMl(sb, letB.Value);
                sb.Append("</mrow>");
                break;

            case FunctionDefinition fnDef:
                WriteFunctionDefinitionMathMl(sb, fnDef);
                break;

            case UnitDefinition unitDef:
                sb.Append("<mrow><mtext>unit&#xA0;</mtext><mtext>")
                  .Append(EscapeHtml(unitDef.Name))
                  .Append("</mtext><mo>=</mo>");
                if (unitDef.Coefficient is not NumberLiteral { Value: 1m, IsInteger: true })
                {
                    WriteMathMl(sb, unitDef.Coefficient);
                    sb.Append("<mspace width=\"0.2em\"/>");
                }

                sb.Append(FormatUnitMathMl(unitDef.Definition));
                sb.Append("</mrow>");
                break;

            case LoadStatement load:
                sb.Append("<mrow><mtext>load&#xA0;</mtext><mtext>&quot;")
                  .Append(EscapeHtml(load.Path))
                  .Append("&quot;</mtext></mrow>");
                break;

            case Ast.Program prog:
                sb.Append("<mrow>");
                for (var i = 0; i < prog.Statements.Length; i++)
                {
                    if (i > 0) sb.Append("<mo>;</mo><mspace width=\"0.4em\"/>");
                    WriteMathMl(sb, prog.Statements[i]);
                }

                sb.Append("</mrow>");
                break;

            default:
                sb.Append("<mtext>").Append(EscapeHtml(expr.ToString())).Append("</mtext>");
                break;
        }
    }

    private static void WriteNumberMathMl(StringBuilder sb, NumberLiteral num)
    {
        var text = FormatNumberText(num);
        var expIdx = text.IndexOfAny(['e', 'E']);
        if (expIdx > 0)
        {
            var mantissa = text[..expIdx];
            var exp = text[(expIdx + 1)..].TrimStart('+');
            sb.Append("<mrow><mn>").Append(EscapeHtml(mantissa))
              .Append("</mn><mo>&#xD7;</mo><msup><mn>10</mn><mn>")
              .Append(EscapeHtml(exp)).Append("</mn></msup></mrow>");
            return;
        }

        sb.Append("<mn>").Append(EscapeHtml(text)).Append("</mn>");
    }

    private static void WriteComplexMathMl(StringBuilder sb, ComplexLiteral cx)
    {
        if (cx.Real == 0m && cx.Imaginary != 0m)
        {
            if (cx.Imaginary == 1m)
            {
                sb.Append("<mi>i</mi>");
                return;
            }

            if (cx.Imaginary == -1m)
            {
                sb.Append("<mrow><mo>&#x2212;</mo><mi>i</mi></mrow>");
                return;
            }

            sb.Append("<mrow><mn>")
              .Append(EscapeHtml(cx.Imaginary.ToString("G29", CultureInfo.InvariantCulture)))
              .Append("</mn><mi>i</mi></mrow>");
            return;
        }

        if (cx.Imaginary == 0m)
        {
            sb.Append("<mn>")
              .Append(EscapeHtml(cx.Real.ToString("G29", CultureInfo.InvariantCulture)))
              .Append("</mn>");
            return;
        }

        var op = cx.Imaginary < 0m ? "&#x2212;" : "+";
        var absIm = Math.Abs(cx.Imaginary);
        sb.Append("<mrow><mn>")
          .Append(EscapeHtml(cx.Real.ToString("G29", CultureInfo.InvariantCulture)))
          .Append("</mn><mo>").Append(op).Append("</mo>");
        if (absIm != 1m)
        {
            sb.Append("<mn>").Append(EscapeHtml(absIm.ToString("G29", CultureInfo.InvariantCulture))).Append("</mn>");
        }

        sb.Append("<mi>i</mi></mrow>");
    }

    private static void WriteIdentifierMathMl(StringBuilder sb, string name)
    {
        if (GreekAndMathSymbols.TryGetValue(name, out var sym))
        {
            sb.Append("<mi>").Append(sym.MathMl).Append("</mi>");
            return;
        }

        if (TrySplitSubscript(name, out var basePart, out var subPart))
        {
            sb.Append("<msub>");
            WriteIdentifierAtomMathMl(sb, basePart);
            WriteSubscriptMathMl(sb, subPart);
            sb.Append("</msub>");
            return;
        }

        WriteIdentifierAtomMathMl(sb, name);
    }

    private static void WriteIdentifierAtomMathMl(StringBuilder sb, string part)
    {
        if (GreekAndMathSymbols.TryGetValue(part, out var sym))
        {
            sb.Append("<mi>").Append(sym.MathMl).Append("</mi>");
        }
        else
        {
            sb.Append("<mi>").Append(EscapeHtml(part)).Append("</mi>");
        }
    }

    private static void WriteSubscriptMathMl(StringBuilder sb, string sub)
    {
        if (IsAllAsciiDigits(sub))
        {
            sb.Append("<mn>").Append(EscapeHtml(sub)).Append("</mn>");
        }
        else if (sub.Length == 1)
        {
            sb.Append("<mi>").Append(EscapeHtml(sub)).Append("</mi>");
        }
        else
        {
            sb.Append("<mtext>").Append(EscapeHtml(sub)).Append("</mtext>");
        }
    }

    private static void WriteFieldAccessMathMl(StringBuilder sb, FieldAccess fa)
    {
        if (fa.Target is Identifier { Name: "phys" }
            && PhysConstants.TryGetValue(fa.FieldName, out var physSym))
        {
            sb.Append(physSym.MathMl);
            return;
        }

        sb.Append("<mrow>");
        WriteMathMlWithParensIfNeeded(sb, fa.Target, 34, isRight: false);
        sb.Append("<mo>.</mo><mi>").Append(EscapeHtml(fa.FieldName)).Append("</mi></mrow>");
    }

    private static void WriteUnaryMathMl(StringBuilder sb, UnaryOp u)
    {
        sb.Append("<mrow>");
        sb.Append(u.Op == UnaryOperator.Not ? "<mo>&#xAC;</mo>" : "<mo>&#x2212;</mo>");
        var needsParens = GetPrecedence(u.Operand) < 25;
        if (needsParens)
        {
            sb.Append("<mo>(</mo>");
            WriteMathMl(sb, u.Operand);
            sb.Append("<mo>)</mo>");
        }
        else
        {
            WriteMathMl(sb, u.Operand);
        }

        sb.Append("</mrow>");
    }

    private static void WriteBinaryMathMl(StringBuilder sb, BinaryOp b)
    {
        if (b.Op == BinaryOperator.Div)
        {
            sb.Append("<mfrac>");
            WriteMathMl(sb, b.Left);
            WriteMathMl(sb, b.Right);
            sb.Append("</mfrac>");
            return;
        }

        if (b.Op == BinaryOperator.Pow)
        {
            sb.Append("<msup>");
            var baseNeedsParens = NeedsPowerBaseParens(b.Left);
            if (baseNeedsParens)
            {
                sb.Append("<mrow><mo>(</mo>");
                WriteMathMl(sb, b.Left);
                sb.Append("<mo>)</mo></mrow>");
            }
            else
            {
                WriteMathMl(sb, b.Left);
            }

            WriteMathMl(sb, b.Right);
            sb.Append("</msup>");
            return;
        }

        var prec = GetPrecedence(b);
        sb.Append("<mrow>");
        WriteMathMlWithParensIfNeeded(sb, b.Left, prec, isRight: false, parentOp: b.Op);
        sb.Append("<mo>").Append(BinaryOpMathMlSymbol(b.Op)).Append("</mo>");
        WriteMathMlWithParensIfNeeded(sb, b.Right, prec, isRight: true, parentOp: b.Op);
        sb.Append("</mrow>");
    }

    private static void WriteMathMlWithParensIfNeeded(
        StringBuilder sb,
        Expr child,
        int parentPrec,
        bool isRight,
        BinaryOperator? parentOp = null)
    {
        if (NeedsParens(child, parentPrec, isRight, parentOp))
        {
            sb.Append("<mrow><mo>(</mo>");
            WriteMathMl(sb, child);
            sb.Append("<mo>)</mo></mrow>");
        }
        else
        {
            WriteMathMl(sb, child);
        }
    }

    private static void WriteUnitAttachmentMathMl(StringBuilder sb, UnitAttachment ua)
    {
        sb.Append("<mrow>");
        var needsParens = ua.Value is BinaryOp or UnaryOp or IfExpr or PipelineExpr or UnitConversion;
        if (needsParens)
        {
            sb.Append("<mo>(</mo>");
            WriteMathMl(sb, ua.Value);
            sb.Append("<mo>)</mo>");
        }
        else
        {
            WriteMathMl(sb, ua.Value);
        }

        sb.Append("<mspace width=\"0.2em\"/>");
        sb.Append(FormatUnitMathMl(ua.Unit));
        sb.Append("</mrow>");
    }

    private static void WriteApplicationMathMl(StringBuilder sb, FunctionApplication app)
    {
        var (callee, args) = FlattenApplication(app);
        if (callee is Identifier { Name: var name })
        {
            if (name == "sqrt" && args.Count == 1)
            {
                sb.Append("<msqrt>");
                WriteMathMl(sb, args[0]);
                sb.Append("</msqrt>");
                return;
            }

            if (name == "cbrt" && args.Count == 1)
            {
                sb.Append("<mroot>");
                WriteMathMl(sb, args[0]);
                sb.Append("<mn>3</mn></mroot>");
                return;
            }

            if (name == "abs" && args.Count == 1)
            {
                sb.Append("<mrow><mo>|</mo>");
                WriteMathMl(sb, args[0]);
                sb.Append("<mo>|</mo></mrow>");
                return;
            }

            if (name == "integrate" && args.Count == 3)
            {
                sb.Append("<mrow><msubsup><mo>&#x222B;</mo>");
                WriteMathMl(sb, args[1]);
                WriteMathMl(sb, args[2]);
                sb.Append("</msubsup>");
                if (args[0] is ArrowLambda { Params.Length: 1 } lam)
                {
                    WriteMathMl(sb, lam.Body);
                    sb.Append("<mspace width=\"0.2em\"/><mi>d</mi>");
                    WriteIdentifierMathMl(sb, lam.Params[0]);
                }
                else
                {
                    WriteMathMl(sb, args[0]);
                    sb.Append("<mo>(</mo><mi>x</mi><mo>)</mo><mspace width=\"0.2em\"/><mi>d</mi><mi>x</mi>");
                }

                sb.Append("</mrow>");
                return;
            }

            if (name is "deriv" or "autodiff" && args.Count == 2)
            {
                sb.Append("<mrow><msub><mrow><mfrac><mi>d</mi><mrow><mi>d</mi><mi>x</mi></mrow></mfrac><mspace width=\"0.15em\"/>");
                WriteMathMl(sb, args[0]);
                sb.Append("<mo>|</mo></mrow>");
                WriteMathMl(sb, args[1]);
                sb.Append("</msub></mrow>");
                return;
            }

            if (name == "deriv2" && args.Count == 2)
            {
                sb.Append("<mrow><msub><mrow><mfrac><msup><mi>d</mi><mn>2</mn></msup><mrow><mi>d</mi><msup><mi>x</mi><mn>2</mn></msup></mrow></mfrac><mspace width=\"0.15em\"/>");
                WriteMathMl(sb, args[0]);
                sb.Append("<mo>|</mo></mrow>");
                WriteMathMl(sb, args[1]);
                sb.Append("</msub></mrow>");
                return;
            }

            if (name is "grad" or "adGrad" && args.Count == 2)
            {
                sb.Append("<mrow><mo>&#x2207;</mo>");
                WriteMathMl(sb, args[0]);
                sb.Append("<mo>(</mo>");
                WriteMathMl(sb, args[1]);
                sb.Append("<mo>)</mo></mrow>");
                return;
            }

            if (StandardLatexFunctions.ContainsKey(name))
            {
                sb.Append("<mrow><mi mathvariant=\"normal\">").Append(EscapeHtml(name)).Append("</mi><mo>(</mo>");
                for (var i = 0; i < args.Count; i++)
                {
                    if (i > 0) sb.Append("<mo>,</mo>");
                    WriteMathMl(sb, args[i]);
                }

                sb.Append("<mo>)</mo></mrow>");
                return;
            }
        }

        sb.Append("<mrow>");
        WriteMathMl(sb, callee);
        sb.Append("<mo>(</mo>");
        for (var i = 0; i < args.Count; i++)
        {
            if (i > 0) sb.Append("<mo>,</mo>");
            WriteMathMl(sb, args[i]);
        }

        sb.Append("<mo>)</mo></mrow>");
    }

    private static void WriteFunctionDefinitionMathMl(StringBuilder sb, FunctionDefinition fnDef)
    {
        if (fnDef.Body.Statements.IsEmpty)
        {
            sb.Append("<mrow>");
            WriteFunctionHeaderMathMl(sb, fnDef);
            sb.Append("<mo>=</mo>");
            WriteMathMl(sb, fnDef.Body.Return);
            sb.Append("</mrow>");
            return;
        }

        sb.Append("<mtable columnalign=\"left\"><mtr><mtd><mrow>");
        WriteFunctionHeaderMathMl(sb, fnDef);
        sb.Append("<mo>=</mo></mrow></mtd></mtr>");
        foreach (var stmt in fnDef.Body.Statements)
        {
            sb.Append("<mtr><mtd><mrow><mspace width=\"1.2em\"/>");
            WriteMathMl(sb, stmt);
            sb.Append("</mrow></mtd></mtr>");
        }

        sb.Append("<mtr><mtd><mrow><mspace width=\"1.2em\"/>");
        WriteMathMl(sb, fnDef.Body.Return);
        sb.Append("</mrow></mtd></mtr></mtable>");
    }

    private static void WriteFunctionHeaderMathMl(StringBuilder sb, FunctionDefinition fnDef)
    {
        WriteIdentifierMathMl(sb, fnDef.Name);
        sb.Append("<mo>(</mo>");
        for (var i = 0; i < fnDef.Parameters.Length; i++)
        {
            if (i > 0) sb.Append("<mo>,</mo>");
            WriteIdentifierMathMl(sb, fnDef.Parameters[i]);
        }

        sb.Append("<mo>)</mo>");
    }

    // -------------------------------------------------------------------------
    // LaTeX Writer
    // -------------------------------------------------------------------------

    private static void WriteLatex(StringBuilder sb, Expr expr)
    {
        switch (expr)
        {
            case NumberLiteral num:
                WriteNumberLatex(sb, num);
                break;

            case ComplexLiteral cx:
                WriteComplexLatex(sb, cx);
                break;

            case StringLiteral str:
                sb.Append(@"\text{""").Append(EscapeLatexText(str.Value)).Append(@"""}");
                break;

            case BooleanLiteral b:
                sb.Append(b.Value ? @"\mathrm{true}" : @"\mathrm{false}");
                break;

            case NaNLiteral:
                sb.Append(@"\mathrm{NaN}");
                break;

            case Identifier id:
                WriteIdentifierLatex(sb, id.Name);
                break;

            case FieldAccess fa:
                WriteFieldAccessLatex(sb, fa);
                break;

            case UnaryOp u:
                WriteUnaryLatex(sb, u);
                break;

            case BinaryOp b:
                WriteBinaryLatex(sb, b);
                break;

            case UnitAttachment ua:
                WriteUnitAttachmentLatex(sb, ua);
                break;

            case UnitConversion uc:
                WriteLatexWithParensIfNeeded(sb, uc.Value, GetPrecedence(uc), isRight: false);
                sb.Append(@" \Rightarrow ");
                sb.Append(FormatUnitLatex(uc.TargetUnit));
                break;

            case WithUnit wu:
                sb.Append(@"\mathrm{withUnit}(")
                  .Append(FormatUnitLatex(wu.Unit))
                  .Append(", ");
                WriteLatex(sb, wu.Value);
                sb.Append(')');
                break;

            case UnitExpr ue:
                sb.Append(FormatUnitLatex(ue));
                break;

            case FunctionApplication app:
                WriteApplicationLatex(sb, app);
                break;

            case PipelineExpr pipe:
                WriteLatexWithParensIfNeeded(sb, pipe.Left, GetPrecedence(pipe), isRight: false);
                sb.Append(@" \triangleright ");
                WriteLatexWithParensIfNeeded(sb, pipe.Right, GetPrecedence(pipe), isRight: true);
                break;

            case VectorLiteral vec:
                sb.Append(@"\left[");
                for (var i = 0; i < vec.Elements.Length; i++)
                {
                    if (i > 0) sb.Append(", ");
                    WriteLatex(sb, vec.Elements[i]);
                }

                sb.Append(@"\right]");
                break;

            case MatrixLiteral mat:
                sb.Append(@"\begin{bmatrix} ");
                for (var r = 0; r < mat.RowsExprs.Length; r++)
                {
                    if (r > 0) sb.Append(@" \\ ");
                    var row = mat.RowsExprs[r];
                    for (var c = 0; c < row.Length; c++)
                    {
                        if (c > 0) sb.Append(" & ");
                        WriteLatex(sb, row[c]);
                    }
                }

                sb.Append(@" \end{bmatrix}");
                break;

            case RecordLiteral rec:
                sb.Append(@"\{ ");
                for (var i = 0; i < rec.Fields.Length; i++)
                {
                    if (i > 0) sb.Append(", ");
                    var (key, val, _) = rec.Fields[i];
                    sb.Append(@"\mathrm{").Append(EscapeLatexText(key)).Append("}: ");
                    WriteLatex(sb, val);
                }

                sb.Append(@" \}");
                break;

            case Indexing idx:
                WriteLatexWithParensIfNeeded(sb, idx.Collection, 30, isRight: false);
                sb.Append('[');
                WriteLatex(sb, idx.Index);
                if (idx.SecondIndex is not null)
                {
                    sb.Append(", ");
                    WriteLatex(sb, idx.SecondIndex);
                }

                sb.Append(']');
                break;

            case RangeLiteral range:
                WriteLatex(sb, range.Start);
                sb.Append("..");
                if (range.Step is not null)
                {
                    WriteLatex(sb, range.Step);
                    sb.Append("..");
                }

                WriteLatex(sb, range.End);
                break;

            case IfExpr cond:
                sb.Append(@"\text{if } ");
                WriteLatex(sb, cond.Condition);
                sb.Append(@" \text{ then } ");
                WriteLatex(sb, cond.Then);
                sb.Append(@" \text{ else } ");
                WriteLatex(sb, cond.Else);
                break;

            case ArrowLambda lam:
                if (lam.Params.Length == 1)
                {
                    WriteIdentifierLatex(sb, lam.Params[0]);
                }
                else
                {
                    sb.Append('(');
                    for (var i = 0; i < lam.Params.Length; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        WriteIdentifierLatex(sb, lam.Params[i]);
                    }

                    sb.Append(')');
                }

                sb.Append(@" \mapsto ");
                WriteLatex(sb, lam.Body);
                break;

            case Comprehension comp:
                sb.Append(@"\left[");
                WriteLatex(sb, comp.Body);
                for (var i = 0; i < comp.Clauses.Length; i++)
                {
                    var clause = comp.Clauses[i];
                    sb.Append(i == 0 ? @" \text{ for } " : @", \text{ for } ");
                    WriteIdentifierLatex(sb, clause.Variable);
                    sb.Append(@" \in ");
                    WriteLatex(sb, clause.Source);
                }

                if (comp.Filter is not null)
                {
                    sb.Append(@" \text{ if } ");
                    WriteLatex(sb, comp.Filter);
                }

                sb.Append(@"\right]");
                break;

            case LetBinding letB:
                WriteIdentifierLatex(sb, letB.Name);
                sb.Append(" = ");
                WriteLatex(sb, letB.Value);
                break;

            case FunctionDefinition fnDef:
                WriteFunctionDefinitionLatex(sb, fnDef);
                break;

            case UnitDefinition unitDef:
                sb.Append(@"\text{unit } \mathrm{").Append(EscapeLatexText(unitDef.Name)).Append("} = ");
                if (unitDef.Coefficient is not NumberLiteral { Value: 1m, IsInteger: true })
                {
                    WriteLatex(sb, unitDef.Coefficient);
                    sb.Append(@"\,");
                }

                sb.Append(FormatUnitLatex(unitDef.Definition));
                break;

            case LoadStatement load:
                sb.Append(@"\text{load """).Append(EscapeLatexText(load.Path)).Append(@"""}");
                break;

            case Ast.Program prog:
                for (var i = 0; i < prog.Statements.Length; i++)
                {
                    if (i > 0) sb.Append(";\\; ");
                    WriteLatex(sb, prog.Statements[i]);
                }

                break;

            default:
                sb.Append(@"\text{").Append(EscapeLatexText(expr.ToString())).Append('}');
                break;
        }
    }

    private static void WriteNumberLatex(StringBuilder sb, NumberLiteral num)
    {
        var text = FormatNumberText(num);
        var expIdx = text.IndexOfAny(['e', 'E']);
        if (expIdx > 0)
        {
            var mantissa = text[..expIdx];
            var exp = text[(expIdx + 1)..].TrimStart('+');
            sb.Append(mantissa).Append(@" \times 10^{").Append(exp).Append('}');
            return;
        }

        sb.Append(text);
    }

    private static void WriteComplexLatex(StringBuilder sb, ComplexLiteral cx)
    {
        if (cx.Real == 0m && cx.Imaginary != 0m)
        {
            if (cx.Imaginary == 1m) { sb.Append('i'); return; }
            if (cx.Imaginary == -1m) { sb.Append("-i"); return; }
            sb.Append(cx.Imaginary.ToString("G29", CultureInfo.InvariantCulture)).Append('i');
            return;
        }

        if (cx.Imaginary == 0m)
        {
            sb.Append(cx.Real.ToString("G29", CultureInfo.InvariantCulture));
            return;
        }

        var op = cx.Imaginary < 0m ? " - " : " + ";
        var absIm = Math.Abs(cx.Imaginary);
        sb.Append(cx.Real.ToString("G29", CultureInfo.InvariantCulture)).Append(op);
        if (absIm != 1m)
        {
            sb.Append(absIm.ToString("G29", CultureInfo.InvariantCulture));
        }

        sb.Append('i');
    }

    private static void WriteIdentifierLatex(StringBuilder sb, string name)
    {
        if (GreekAndMathSymbols.TryGetValue(name, out var sym))
        {
            sb.Append(sym.Latex);
            return;
        }

        if (TrySplitSubscript(name, out var basePart, out var subPart))
        {
            WriteIdentifierAtomLatex(sb, basePart);
            sb.Append("_{");
            WriteSubscriptLatex(sb, subPart);
            sb.Append('}');
            return;
        }

        WriteIdentifierAtomLatex(sb, name);
    }

    private static void WriteIdentifierAtomLatex(StringBuilder sb, string part)
    {
        if (GreekAndMathSymbols.TryGetValue(part, out var sym))
        {
            sb.Append(sym.Latex);
        }
        else if (part.Length == 1 && char.IsLetter(part[0]))
        {
            sb.Append(part);
        }
        else
        {
            sb.Append(@"\mathrm{").Append(EscapeLatexText(part)).Append('}');
        }
    }

    private static void WriteSubscriptLatex(StringBuilder sb, string sub)
    {
        if (IsAllAsciiDigits(sub))
        {
            sb.Append(sub);
        }
        else if (sub is "min" or "max")
        {
            sb.Append('\\').Append(sub);
        }
        else if (sub.Length == 1 && char.IsLetter(sub[0]))
        {
            sb.Append(sub);
        }
        else
        {
            sb.Append(@"\text{").Append(EscapeLatexText(sub)).Append('}');
        }
    }

    private static void WriteFieldAccessLatex(StringBuilder sb, FieldAccess fa)
    {
        if (fa.Target is Identifier { Name: "phys" }
            && PhysConstants.TryGetValue(fa.FieldName, out var physSym))
        {
            sb.Append(physSym.Latex);
            return;
        }

        WriteLatexWithParensIfNeeded(sb, fa.Target, 34, isRight: false);
        sb.Append(@".\mathrm{").Append(EscapeLatexText(fa.FieldName)).Append('}');
    }

    private static void WriteUnaryLatex(StringBuilder sb, UnaryOp u)
    {
        sb.Append(u.Op == UnaryOperator.Not ? @"\neg " : "-");
        if (GetPrecedence(u.Operand) < 25)
        {
            sb.Append('(');
            WriteLatex(sb, u.Operand);
            sb.Append(')');
        }
        else
        {
            WriteLatex(sb, u.Operand);
        }
    }

    private static void WriteBinaryLatex(StringBuilder sb, BinaryOp b)
    {
        if (b.Op == BinaryOperator.Div)
        {
            sb.Append(@"\frac{");
            WriteLatex(sb, b.Left);
            sb.Append("}{");
            WriteLatex(sb, b.Right);
            sb.Append('}');
            return;
        }

        if (b.Op == BinaryOperator.Pow)
        {
            if (NeedsPowerBaseParens(b.Left))
            {
                sb.Append('(');
                WriteLatex(sb, b.Left);
                sb.Append(')');
            }
            else
            {
                WriteLatex(sb, b.Left);
            }

            sb.Append("^{");
            WriteLatex(sb, b.Right);
            sb.Append('}');
            return;
        }

        var prec = GetPrecedence(b);
        WriteLatexWithParensIfNeeded(sb, b.Left, prec, isRight: false, parentOp: b.Op);
        sb.Append(' ').Append(BinaryOpLatexSymbol(b.Op)).Append(' ');
        WriteLatexWithParensIfNeeded(sb, b.Right, prec, isRight: true, parentOp: b.Op);
    }

    private static void WriteLatexWithParensIfNeeded(
        StringBuilder sb,
        Expr child,
        int parentPrec,
        bool isRight,
        BinaryOperator? parentOp = null)
    {
        if (NeedsParens(child, parentPrec, isRight, parentOp))
        {
            sb.Append('(');
            WriteLatex(sb, child);
            sb.Append(')');
        }
        else
        {
            WriteLatex(sb, child);
        }
    }

    private static void WriteUnitAttachmentLatex(StringBuilder sb, UnitAttachment ua)
    {
        var needsParens = ua.Value is BinaryOp or UnaryOp or IfExpr or PipelineExpr or UnitConversion;
        if (needsParens)
        {
            sb.Append('(');
            WriteLatex(sb, ua.Value);
            sb.Append(')');
        }
        else
        {
            WriteLatex(sb, ua.Value);
        }

        sb.Append(@"\,").Append(FormatUnitLatex(ua.Unit));
    }

    private static void WriteApplicationLatex(StringBuilder sb, FunctionApplication app)
    {
        var (callee, args) = FlattenApplication(app);
        if (callee is Identifier { Name: var name })
        {
            if (name == "sqrt" && args.Count == 1)
            {
                sb.Append(@"\sqrt{");
                WriteLatex(sb, args[0]);
                sb.Append('}');
                return;
            }

            if (name == "cbrt" && args.Count == 1)
            {
                sb.Append(@"\sqrt[3]{");
                WriteLatex(sb, args[0]);
                sb.Append('}');
                return;
            }

            if (name == "abs" && args.Count == 1)
            {
                sb.Append(@"\left|");
                WriteLatex(sb, args[0]);
                sb.Append(@"\right|");
                return;
            }

            if (name == "integrate" && args.Count == 3)
            {
                sb.Append(@"\int_{");
                WriteLatex(sb, args[1]);
                sb.Append("}^{");
                WriteLatex(sb, args[2]);
                sb.Append("} ");
                if (args[0] is ArrowLambda { Params.Length: 1 } lam)
                {
                    WriteLatex(sb, lam.Body);
                    sb.Append(@"\,d");
                    WriteIdentifierLatex(sb, lam.Params[0]);
                }
                else
                {
                    WriteLatex(sb, args[0]);
                    sb.Append(@"(x)\,dx");
                }

                return;
            }

            if (name is "deriv" or "autodiff" && args.Count == 2)
            {
                sb.Append(@"\left.\frac{d}{dx} ");
                WriteLatex(sb, args[0]);
                sb.Append(@"\right|_{");
                WriteLatex(sb, args[1]);
                sb.Append('}');
                return;
            }

            if (name == "deriv2" && args.Count == 2)
            {
                sb.Append(@"\left.\frac{d^2}{dx^2} ");
                WriteLatex(sb, args[0]);
                sb.Append(@"\right|_{");
                WriteLatex(sb, args[1]);
                sb.Append('}');
                return;
            }

            if (name is "grad" or "adGrad" && args.Count == 2)
            {
                sb.Append(@"\nabla ");
                WriteLatex(sb, args[0]);
                sb.Append('(');
                WriteLatex(sb, args[1]);
                sb.Append(')');
                return;
            }

            if (StandardLatexFunctions.TryGetValue(name, out var latexFn))
            {
                sb.Append(latexFn).Append('(');
                for (var i = 0; i < args.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    WriteLatex(sb, args[i]);
                }

                sb.Append(')');
                return;
            }
        }

        WriteLatex(sb, callee);
        sb.Append('(');
        for (var i = 0; i < args.Count; i++)
        {
            if (i > 0) sb.Append(", ");
            WriteLatex(sb, args[i]);
        }

        sb.Append(')');
    }

    private static void WriteFunctionDefinitionLatex(StringBuilder sb, FunctionDefinition fnDef)
    {
        if (fnDef.Body.Statements.IsEmpty)
        {
            WriteFunctionHeaderLatex(sb, fnDef);
            sb.Append(" = ");
            WriteLatex(sb, fnDef.Body.Return);
            return;
        }

        sb.Append(@"\begin{aligned} ");
        WriteFunctionHeaderLatex(sb, fnDef);
        sb.Append(@" &= \\ ");
        foreach (var stmt in fnDef.Body.Statements)
        {
            sb.Append(@"&\quad ");
            WriteLatex(sb, stmt);
            sb.Append(@" \\ ");
        }

        sb.Append(@"&\quad ");
        WriteLatex(sb, fnDef.Body.Return);
        sb.Append(@" \end{aligned}");
    }

    private static void WriteFunctionHeaderLatex(StringBuilder sb, FunctionDefinition fnDef)
    {
        WriteIdentifierLatex(sb, fnDef.Name);
        sb.Append('(');
        for (var i = 0; i < fnDef.Parameters.Length; i++)
        {
            if (i > 0) sb.Append(", ");
            WriteIdentifierLatex(sb, fnDef.Parameters[i]);
        }

        sb.Append(')');
    }

    // -------------------------------------------------------------------------
    // Shared Helpers (Units, Precedence, Escaping)
    // -------------------------------------------------------------------------

    private static void WriteUnitFactorsMathMl(StringBuilder sb, ImmutableArray<UnitFactor> factors)
    {
        var num = new List<UnitFactor>();
        var den = new List<UnitFactor>();
        foreach (var f in factors)
        {
            if (f.Exponent >= 0) num.Add(f);
            else den.Add(f);
        }

        var multi = factors.Length > 1;
        if (multi) sb.Append("<mrow>");

        if (num.Count > 0)
        {
            for (var i = 0; i < num.Count; i++)
            {
                if (i > 0) sb.Append("<mo>&#xB7;</mo>");
                WriteUnitAtomMathMl(sb, num[i].Name, num[i].Exponent);
            }

            if (den.Count > 0)
            {
                sb.Append("<mo>/</mo>");
                if (den.Count > 1) sb.Append("<mo>(</mo>");
                for (var i = 0; i < den.Count; i++)
                {
                    if (i > 0) sb.Append("<mo>&#xB7;</mo>");
                    WriteUnitAtomMathMl(sb, den[i].Name, -den[i].Exponent);
                }

                if (den.Count > 1) sb.Append("<mo>)</mo>");
            }
        }
        else
        {
            for (var i = 0; i < den.Count; i++)
            {
                if (i > 0) sb.Append("<mo>&#xB7;</mo>");
                WriteUnitAtomMathMl(sb, den[i].Name, den[i].Exponent);
            }
        }

        if (multi) sb.Append("</mrow>");
    }

    private static void WriteUnitFactorsLatex(StringBuilder sb, ImmutableArray<UnitFactor> factors)
    {
        var num = new List<UnitFactor>();
        var den = new List<UnitFactor>();
        foreach (var f in factors)
        {
            if (f.Exponent >= 0) num.Add(f);
            else den.Add(f);
        }

        if (num.Count > 0)
        {
            for (var i = 0; i < num.Count; i++)
            {
                if (i > 0) sb.Append(@"\cdot");
                WriteUnitAtomLatex(sb, num[i].Name, num[i].Exponent);
            }

            if (den.Count > 0)
            {
                sb.Append('/');
                if (den.Count > 1) sb.Append('(');
                for (var i = 0; i < den.Count; i++)
                {
                    if (i > 0) sb.Append(@"\cdot");
                    WriteUnitAtomLatex(sb, den[i].Name, -den[i].Exponent);
                }

                if (den.Count > 1) sb.Append(')');
            }
        }
        else
        {
            for (var i = 0; i < den.Count; i++)
            {
                if (i > 0) sb.Append(@"\cdot");
                WriteUnitAtomLatex(sb, den[i].Name, den[i].Exponent);
            }
        }
    }

    private static void WriteUnitAtomMathMl(StringBuilder sb, string name, int exponent)
    {
        if (exponent == 1)
        {
            sb.Append("<mtext>").Append(EscapeHtml(name)).Append("</mtext>");
        }
        else
        {
            sb.Append("<msup><mtext>").Append(EscapeHtml(name)).Append("</mtext><mn>")
              .Append(exponent.ToString(CultureInfo.InvariantCulture)).Append("</mn></msup>");
        }
    }

    private static void WriteUnitAtomLatex(StringBuilder sb, string name, int exponent)
    {
        sb.Append(@"\mathrm{").Append(EscapeLatexText(name)).Append('}');
        if (exponent != 1)
        {
            sb.Append("^{").Append(exponent.ToString(CultureInfo.InvariantCulture)).Append('}');
        }
    }

    private static List<(char Op, string Name, int Exp)> ParseUnitDisplayTokens(string displayName)
    {
        var result = new List<(char Op, string Name, int Exp)>();
        var i = 0;
        var pendingOp = '\0';

        while (i < displayName.Length)
        {
            while (i < displayName.Length && char.IsWhiteSpace(displayName[i]))
            {
                i++;
            }

            if (i >= displayName.Length)
            {
                break;
            }

            var ch = displayName[i];
            if (ch is '*' or '/' or '·')
            {
                pendingOp = ch == '/' ? '/' : '*';
                i++;
                continue;
            }

            var start = i;
            while (i < displayName.Length
                   && !char.IsWhiteSpace(displayName[i])
                   && displayName[i] is not ('*' or '/' or '·' or '^'))
            {
                i++;
            }

            var name = displayName[start..i];
            var exp = 1;
            if (i < displayName.Length && displayName[i] == '^')
            {
                i++;
                var expStart = i;
                if (i < displayName.Length && displayName[i] is '+' or '-')
                {
                    i++;
                }

                while (i < displayName.Length && char.IsAsciiDigit(displayName[i]))
                {
                    i++;
                }

                if (int.TryParse(displayName[expStart..i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedExp))
                {
                    exp = parsedExp;
                }
            }

            if (name.Length > 0)
            {
                result.Add((pendingOp, name, exp));
                pendingOp = '*';
            }
        }

        return result;
    }

    private static (Expr Callee, List<Expr> Args) FlattenApplication(FunctionApplication app)
    {
        var args = new List<Expr>();
        Expr current = app;
        while (current is FunctionApplication fa)
        {
            args.Add(fa.Argument);
            current = fa.Callee;
        }

        args.Reverse();
        return (current, args);
    }

    private static int GetPrecedence(Expr expr) => expr switch
    {
        RangeLiteral => 2,
        UnitConversion => 4,
        IfExpr => 6,
        PipelineExpr => 8,
        BinaryOp { Op: BinaryOperator.Or } => 10,
        BinaryOp { Op: BinaryOperator.And } => 12,
        BinaryOp { Op: BinaryOperator.Eq or BinaryOperator.Ne } => 14,
        BinaryOp { Op: BinaryOperator.Lt or BinaryOperator.Le or BinaryOperator.Gt or BinaryOperator.Ge } => 16,
        BinaryOp { Op: BinaryOperator.Add or BinaryOperator.Sub or BinaryOperator.DotAdd or BinaryOperator.DotSub } => 18,
        BinaryOp { Op: BinaryOperator.Mul or BinaryOperator.Div or BinaryOperator.Mod or BinaryOperator.DotMul or BinaryOperator.DotDiv } => 20,
        BinaryOp { Op: BinaryOperator.PlusMinus } => 22,
        UnaryOp => 25,
        BinaryOp { Op: BinaryOperator.Pow or BinaryOperator.DotPow } => 26,
        UnitAttachment => 28,
        Indexing => 30,
        FunctionApplication or FieldAccess => 34,
        _ => 100,
    };

    private static bool NeedsPowerBaseParens(Expr baseExpr) => baseExpr switch
    {
        BinaryOp => true,
        UnaryOp => true,
        UnitAttachment => true,
        UnitConversion => true,
        IfExpr => true,
        PipelineExpr => true,
        ArrowLambda => true,
        ComplexLiteral { Real: not 0m, Imaginary: not 0m } => true,
        _ => false,
    };

    private static bool NeedsParens(Expr child, int parentPrec, bool isRight, BinaryOperator? parentOp)
    {
        var childPrec = GetPrecedence(child);
        if (childPrec < parentPrec)
        {
            return true;
        }

        if (childPrec == parentPrec && isRight && parentOp is not null)
        {
            return parentOp is BinaryOperator.Sub or BinaryOperator.DotSub
                or BinaryOperator.Mod or BinaryOperator.DotDiv
                or BinaryOperator.Div;
        }

        return false;
    }

    private static string BinaryOpMathMlSymbol(BinaryOperator op) => op switch
    {
        BinaryOperator.Add => "+",
        BinaryOperator.Sub => "&#x2212;",
        BinaryOperator.Mul => "&#xB7;",
        BinaryOperator.Div => "/",
        BinaryOperator.Mod => "mod",
        BinaryOperator.Pow => "^",
        BinaryOperator.Eq => "==",
        BinaryOperator.Ne => "&#x2260;",
        BinaryOperator.Lt => "&lt;",
        BinaryOperator.Le => "&#x2264;",
        BinaryOperator.Gt => "&gt;",
        BinaryOperator.Ge => "&#x2265;",
        BinaryOperator.And => "&#x2227;",
        BinaryOperator.Or => "&#x2228;",
        BinaryOperator.DotAdd => ".+",
        BinaryOperator.DotSub => ".-",
        BinaryOperator.DotMul => ".*",
        BinaryOperator.DotDiv => "./",
        BinaryOperator.DotPow => ".^",
        BinaryOperator.PlusMinus => "&#xB1;",
        _ => "?",
    };

    private static string BinaryOpLatexSymbol(BinaryOperator op) => op switch
    {
        BinaryOperator.Add => "+",
        BinaryOperator.Sub => "-",
        BinaryOperator.Mul => @"\cdot",
        BinaryOperator.Div => "/",
        BinaryOperator.Mod => @"\bmod",
        BinaryOperator.Pow => "^",
        BinaryOperator.Eq => "==",
        BinaryOperator.Ne => @"\neq",
        BinaryOperator.Lt => "<",
        BinaryOperator.Le => @"\le",
        BinaryOperator.Gt => ">",
        BinaryOperator.Ge => @"\ge",
        BinaryOperator.And => @"\land",
        BinaryOperator.Or => @"\lor",
        BinaryOperator.DotAdd => ".+",
        BinaryOperator.DotSub => ".-",
        BinaryOperator.DotMul => ".*",
        BinaryOperator.DotDiv => "./",
        BinaryOperator.DotPow => ".^",
        BinaryOperator.PlusMinus => @"\pm",
        _ => "?",
    };

    private static string FormatNumberText(NumberLiteral num)
    {
        if (!string.IsNullOrWhiteSpace(num.RawText))
        {
            return num.RawText;
        }

        var s = num.Value.ToString("G29", CultureInfo.InvariantCulture);
        if (num.IsFloat && !s.Contains('.') && !s.Contains('e') && !s.Contains('E'))
        {
            s += ".0";
        }

        return s;
    }

    private static bool TrySplitSubscript(string name, out string basePart, out string subPart)
    {
        var idx = name.IndexOf('_');
        if (idx > 0 && idx < name.Length - 1 && name.IndexOf('_', idx + 1) < 0)
        {
            basePart = name[..idx];
            subPart = name[(idx + 1)..];
            return true;
        }

        basePart = string.Empty;
        subPart = string.Empty;
        return false;
    }

    private static bool IsAllAsciiDigits(string s)
    {
        if (s.Length == 0)
        {
            return false;
        }

        foreach (var ch in s)
        {
            if (!char.IsAsciiDigit(ch))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Escapes HTML/XML special characters for safe MathML and HTML embedding.</summary>
    internal static string EscapeHtml(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(text.Length + 8);
        foreach (var ch in text)
        {
            switch (ch)
            {
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case '"': sb.Append("&quot;"); break;
                case '\'': sb.Append("&#39;"); break;
                default: sb.Append(ch); break;
            }
        }

        return sb.ToString();
    }

    /// <summary>Escapes LaTeX special characters inside <c>\text{...}</c> / <c>\mathrm{...}</c>.</summary>
    internal static string EscapeLatexText(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(text.Length + 8);
        foreach (var ch in text)
        {
            switch (ch)
            {
                case '\\': sb.Append(@"\textbackslash{}"); break;
                case '{': sb.Append(@"\{"); break;
                case '}': sb.Append(@"\}"); break;
                case '$': sb.Append(@"\$"); break;
                case '&': sb.Append(@"\&"); break;
                case '%': sb.Append(@"\%"); break;
                case '#': sb.Append(@"\#"); break;
                case '_': sb.Append(@"\_"); break;
                case '^': sb.Append(@"\textasciicircum{}"); break;
                case '~': sb.Append(@"\textasciitilde{}"); break;
                default: sb.Append(ch); break;
            }
        }

        return sb.ToString();
    }
}
