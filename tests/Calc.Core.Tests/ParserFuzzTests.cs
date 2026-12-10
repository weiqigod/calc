using System.Diagnostics;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Lexing;
using Calc.Core.Parsing;
using Calc.Core.Units;
using Xunit.Sdk;

namespace Calc.Core.Tests;

public sealed class ParserFuzzTests
{
    private const int DefaultCiCases = 10_000;
    private const ulong DefaultSeed = 12_648_430; // 0x00C0FFEE
    private const int MaxTokensPerCase = 32;

    private static readonly TokenKind[] FuzzKinds =
        Enum.GetValues<TokenKind>()
            .Where(kind => kind != TokenKind.Eof)
            .ToArray();

    private static readonly string[] IdentifierLexemes =
        ["x", "value", "sqrt", "map", "m", "unit", "load", "withUnit"];

    [Fact]
    [Trait("Category", "ParserFuzz")]
    public void ParseProgram_RandomTokenStreams_NeverCrash()
    {
        var caseCount = ReadPositiveInt("CALC_PARSER_FUZZ_CASES", DefaultCiCases);
        var seed = ReadSeed("CALC_PARSER_FUZZ_SEED", DefaultSeed);
        var random = new DeterministicRandom(seed);
        var units = new UnitRegistry();
        var modeledErrors = new Dictionary<ErrorKind, long>();
        long validPrograms = 0;
        var stopwatch = Stopwatch.StartNew();

        for (var caseIndex = 0; caseIndex < caseCount; caseIndex++)
        {
            var tokens = GenerateCase(ref random);
            try
            {
                _ = new Parser(tokens, units).ParseProgram();
                validPrograms++;
            }
            catch (CalcError error)
            {
                modeledErrors[error.Kind] = modeledErrors.GetValueOrDefault(error.Kind) + 1;
            }
            catch (Exception error)
            {
                var trace = string.Join(' ', tokens.Select(token =>
                    $"{token.Kind}({token.Lexeme})"));
                throw new XunitException(
                    $"unmodeled parser exception at case {caseIndex}, seed {seed}: "
                    + $"{error.GetType().Name}: {error.Message}; tokens: {trace}");
            }
        }

        stopwatch.Stop();
        var errorSummary = string.Join(
            ',',
            modeledErrors.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}:{pair.Value}"));
        Console.WriteLine(
            $"parser-fuzz: PASS cases={caseCount} seed={seed} valid={validPrograms} "
            + $"modeled_errors={caseCount - validPrograms} elapsed_ms={stopwatch.ElapsedMilliseconds} "
            + $"error_kinds=[{errorSummary}]");
    }

    private static Token[] GenerateCase(ref DeterministicRandom random)
    {
        var tokenCount = random.NextInt(MaxTokensPerCase + 1);
        var tokens = new Token[tokenCount + 1];
        var column = 1;

        for (var index = 0; index < tokenCount; index++)
        {
            var kind = FuzzKinds[random.NextInt(FuzzKinds.Length)];
            tokens[index] = CreateToken(kind, column, ref random);
            column += Math.Max(1, tokens[index].Span.Length) + random.NextInt(2);
        }

        tokens[tokenCount] = new Token(
            TokenKind.Eof,
            string.Empty,
            new SourceSpan(1, column, 0),
            null);
        return tokens;
    }

    private static Token CreateToken(
        TokenKind kind,
        int column,
        ref DeterministicRandom random)
    {
        var integerValue = kind == TokenKind.Integer ? random.NextInt(10) : 0;
        var lexeme = kind switch
        {
            TokenKind.Integer => integerValue.ToString(System.Globalization.CultureInfo.InvariantCulture),
            TokenKind.Float => "1.5",
            TokenKind.Identifier => IdentifierLexemes[random.NextInt(IdentifierLexemes.Length)],
            TokenKind.Let => "let",
            TokenKind.True => "true",
            TokenKind.False => "false",
            TokenKind.If => "if",
            TokenKind.Then => "then",
            TokenKind.Else => "else",
            TokenKind.NaN => "NaN",
            TokenKind.Equals => "=",
            TokenKind.FatArrow => "=>",
            TokenKind.EqualEqual => "==",
            TokenKind.BangEqual => "!=",
            TokenKind.Less => "<",
            TokenKind.LessEqual => "<=",
            TokenKind.Greater => ">",
            TokenKind.GreaterEqual => ">=",
            TokenKind.AmpAmp => "&&",
            TokenKind.PipePipe => "||",
            TokenKind.PipeForward => "|>",
            TokenKind.Bang => "!",
            TokenKind.Plus => "+",
            TokenKind.Minus => "-",
            TokenKind.Star => "*",
            TokenKind.Slash => "/",
            TokenKind.Caret => "^",
            TokenKind.Percent => "%",
            TokenKind.LParen => "(",
            TokenKind.RParen => ")",
            TokenKind.LBracket => "[",
            TokenKind.RBracket => "]",
            TokenKind.LBrace => "{",
            TokenKind.RBrace => "}",
            TokenKind.Colon => ":",
            TokenKind.Dot => ".",
            TokenKind.Comma => ",",
            TokenKind.Semicolon => ";",
            TokenKind.Newline => "\n",
            TokenKind.Indent => "<indent>",
            TokenKind.Dedent => "<dedent>",
            TokenKind.Complex => "1i",
            TokenKind.String => "text",
            TokenKind.Arrow => "->",
            TokenKind.For => "for",
            TokenKind.In => "in",
            TokenKind.Underscore => "_",
            TokenKind.DotDot => "..",
            TokenKind.DotStar => ".*",
            TokenKind.DotSlash => "./",
            TokenKind.DotCaret => ".^",
            TokenKind.DotPlus => ".+",
            TokenKind.DotMinus => ".-",
            TokenKind.Eof => string.Empty,
            _ => kind.ToString(),
        };

        object? value = kind switch
        {
            TokenKind.Integer => (long)integerValue,
            TokenKind.Float => 1.5m,
            TokenKind.Complex => (0m, 1m),
            TokenKind.String => lexeme,
            _ => null,
        };

        return new Token(
            kind,
            lexeme,
            new SourceSpan(1, column, Math.Max(1, lexeme.Length)),
            value);
    }

    private static int ReadPositiveInt(string name, int fallback) =>
        int.TryParse(System.Environment.GetEnvironmentVariable(name), out var value) && value > 0
            ? value
            : fallback;

    private static ulong ReadSeed(string name, ulong fallback) =>
        ulong.TryParse(System.Environment.GetEnvironmentVariable(name), out var value)
            ? value
            : fallback;

    private struct DeterministicRandom(ulong seed)
    {
        private ulong _state = seed == 0 ? 0x9E3779B97F4A7C15UL : seed;

        public int NextInt(int exclusiveMaximum) =>
            (int)(NextUInt64() % (uint)exclusiveMaximum);

        private ulong NextUInt64()
        {
            var value = _state;
            value ^= value >> 12;
            value ^= value << 25;
            value ^= value >> 27;
            _state = value;
            return value * 0x2545F4914F6CDD1DUL;
        }
    }
}
