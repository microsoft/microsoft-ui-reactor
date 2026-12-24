namespace Microsoft.UI.Reactor.Core;

// The DSL stores ordinary dictionaries behind IReadOnlyDictionary. Enumerating through
// that interface boxes once per non-empty dictionary on each diff, even on a skip.
internal static class DictionaryIteration
{
    internal static bool HasOrdinalKeys<T>(this IReadOnlyDictionary<string, T> values)
    {
        if (values.GetType() != typeof(Dictionary<string, T>)) return false;
        var comparer = ((Dictionary<string, T>)values).Comparer;
        return comparer == EqualityComparer<string>.Default || comparer == StringComparer.Ordinal;
    }

    internal static Entries<TKey, TValue> UnboxedEntries<TKey, TValue>(this IReadOnlyDictionary<TKey, TValue> source)
        where TKey : notnull => new(source);

    internal readonly struct Entries<TKey, TValue>(IReadOnlyDictionary<TKey, TValue> source) where TKey : notnull
    {
        public Enumerator GetEnumerator() => new(source);

        public struct Enumerator : IDisposable
        {
            private Dictionary<TKey, TValue>.Enumerator _ordinary;
            private readonly IEnumerator<KeyValuePair<TKey, TValue>>? _other;

            internal Enumerator(IReadOnlyDictionary<TKey, TValue> source)
            {
                // A subclass can reimplement interface enumeration.
                if (source.GetType() == typeof(Dictionary<TKey, TValue>))
                    _ordinary = ((Dictionary<TKey, TValue>)source).GetEnumerator();
                else
                    _other = source.GetEnumerator();
            }

            public readonly KeyValuePair<TKey, TValue> Current => _other?.Current ?? _ordinary.Current;
            public bool MoveNext() => _other?.MoveNext() ?? _ordinary.MoveNext();
            public void Dispose()
            {
                if (_other is not null) _other.Dispose();
                else _ordinary.Dispose();
            }
        }
    }
}
