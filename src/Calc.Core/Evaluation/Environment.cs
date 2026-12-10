using System.Collections.Immutable;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Types;

namespace Calc.Core.Evaluation;

/// <summary>
/// An immutable, snapshot-able mapping of bound names to values. Binding returns a
/// <em>new</em> environment rather than mutating, so shadowing is a new binding and
/// any prior environment stays valid (the substrate <c>:undo</c> will build on).
/// This type has zero I/O dependencies (Calc.Core boundary).
/// </summary>
public sealed record Environment
{
    private readonly ImmutableDictionary<string, CalcValue> _bindings;
    private readonly ImmutableArray<string> _bindingOrder;

    /// <summary>An environment with no bindings and the default deterministic PRNG state.</summary>
    public static readonly Environment Empty = new(
        ImmutableDictionary<string, CalcValue>.Empty,
        ImmutableArray<string>.Empty,
        PrngState.Default);

    /// <summary>The immutable deterministic PRNG state carried by this environment snapshot.</summary>
    public PrngState RngState { get; }

    private Environment(
        ImmutableDictionary<string, CalcValue> bindings,
        ImmutableArray<string> bindingOrder,
        PrngState rngState)
    {
        _bindings = bindings;
        _bindingOrder = bindingOrder;
        RngState = rngState;
    }

    /// <summary>
    /// Returns a new environment with <see cref="RngState"/> updated to <paramref name="state"/>,
    /// or this same instance if the state is unchanged.
    /// </summary>
    /// <param name="state">The new PRNG state.</param>
    /// <returns>An environment carrying <paramref name="state"/>.</returns>
    public Environment WithRngState(PrngState state) =>
        state == RngState ? this : new(_bindings, _bindingOrder, state);

    /// <summary>
    /// Returns a new environment with <paramref name="name"/> bound to
    /// <paramref name="value"/>, shadowing any existing binding of that name.
    /// </summary>
    /// <param name="name">The name to bind.</param>
    /// <param name="value">The value to associate with the name.</param>
    /// <returns>A new environment containing the new binding.</returns>
    public Environment Bind(string name, CalcValue value)
    {
        var nextOrder = _bindings.ContainsKey(name)
            ? _bindingOrder.Remove(name).Add(name)
            : _bindingOrder.Add(name);
        return new(_bindings.SetItem(name, value), nextOrder, RngState);
    }

    /// <summary>
    /// Returns a new environment with <paramref name="name"/> removed. If the name is
    /// not currently bound, the environment is returned unchanged.
    /// Used by <see cref="Session.MergeImport"/> to clear per-file bindings before
    /// re-introducing fresh ones (spec §11: reload replaces, not accumulates).
    /// </summary>
    /// <param name="name">The name to remove.</param>
    /// <returns>A new environment without the binding for <paramref name="name"/>.</returns>
    public Environment Unbind(string name) =>
        _bindings.ContainsKey(name)
            ? new(_bindings.Remove(name), _bindingOrder.Remove(name), RngState)
            : this;

    /// <summary>The names currently bound in this environment (for did-you-mean).</summary>
    public IEnumerable<string> BoundNames => _bindings.Keys;

    /// <summary>
    /// The names currently bound to user-defined functions. The parser uses this
    /// runtime type information to distinguish <c>f [1,2]</c> from value indexing.
    /// </summary>
    public IEnumerable<string> CallableNames =>
        _bindingOrder.Where(name => _bindings[name] is FunctionValue);

    /// <summary>
    /// The currently bound name/value pairs in definition order. Rebinding a name moves
    /// it to the end, representing the newest visible definition.
    /// </summary>
    public IEnumerable<(string Name, CalcValue Value)> Bindings =>
        _bindingOrder.Select(name => (name, _bindings[name]));

    /// <summary>
    /// Tries to resolve a name without throwing. Returns <see langword="true"/> and
    /// sets <paramref name="value"/> when the name is bound; otherwise returns
    /// <see langword="false"/> and sets <paramref name="value"/> to
    /// <see langword="null"/>.
    /// </summary>
    /// <param name="name">The name to look up.</param>
    /// <param name="value">The bound value, or <see langword="null"/> on miss.</param>
    /// <returns><see langword="true"/> when the name is bound.</returns>
    public bool TryLookup(string name, out CalcValue? value) =>
        _bindings.TryGetValue(name, out value);

    /// <summary>Resolves a name to its value.</summary>
    /// <param name="name">The name to look up.</param>
    /// <param name="span">The source location, for error reporting.</param>
    /// <returns>The value bound to the name.</returns>
    /// <exception cref="CalcError"><see cref="ErrorKind.Undefined"/> when unbound.</exception>
    public CalcValue Lookup(string name, SourceSpan span)
    {
        if (_bindings.TryGetValue(name, out var value))
        {
            return value;
        }

        var suggestion = StringDistance.Suggest(name, _bindings.Keys);
        // DYM moves into the message per spec §13 inline form (P5-002).
        var message = suggestion is null
            ? $"undefined variable '{name}'"
            : $"undefined variable '{name}'; did you mean '{suggestion}'?";
        throw new CalcError(ErrorKind.Undefined, span, message, suggestion: suggestion);
    }
}
