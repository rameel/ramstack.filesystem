namespace Ramstack.FileSystem.Utilities;

/// <summary>
/// Provides extension methods for the <see cref="IEnumerable{T}"/>.
/// </summary>
internal static class EnumerableExtensions
{
    /// <summary>
    /// Converts an enumerable sequence to an async-enumerable sequence.
    /// </summary>
    /// <typeparam name="T">The type of the elements in the source sequence.</typeparam>
    /// <param name="source">The enumerable sequence to convert to an async-enumerable sequence.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the enumeration,
    /// in addition to the one passed to <see cref="IAsyncEnumerable{T}.GetAsyncEnumerator(CancellationToken)"/>.</param>
    /// <returns>
    /// The async-enumerable sequence whose elements are pulled from the given enumerable sequence.
    /// </returns>
    public static IAsyncEnumerable<T> ToAsyncEnumerable<T>(this IEnumerable<T> source, CancellationToken cancellationToken) =>
        new AsyncEnumerableAdapter<T>(source, cancellationToken);

    #region Inner type: AsyncEnumerableAdapter

    /// <summary>
    /// Wraps the <see cref="IEnumerable{T}"/> to the <see cref="IAsyncEnumerable{T}"/>.
    /// </summary>
    /// <typeparam name="T">The type of the elements in the collection.</typeparam>
    /// <param name="source">The <see cref="IEnumerable{T}"/> to wrap.</param>
    /// <param name="sourceToken">The cancellation token passed when the sequence was created.</param>
    private sealed class AsyncEnumerableAdapter<T>(IEnumerable<T> source, CancellationToken sourceToken) : IAsyncEnumerable<T>
    {
        /// <inheritdoc cref="IAsyncEnumerable{T}.GetAsyncEnumerator(CancellationToken)" />
        public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken) =>
            new AsyncEnumeratorAdapter<T>(source.GetEnumerator(), sourceToken, cancellationToken);
    }

    #endregion

    #region Inner type: AsyncEnumeratorAdapter

    /// <summary>
    /// Wraps the <see cref="IEnumerator{T}"/> to the <see cref="IAsyncEnumerator{T}"/>.
    /// </summary>
    /// <typeparam name="T">The type of the elements in the collection.</typeparam>
    /// <param name="enumerator">The <see cref="IEnumerator{T}"/> to wrap.</param>
    /// <param name="sourceToken">The cancellation token passed when the sequence was created.</param>
    /// <param name="enumeratorToken">The cancellation token passed when the enumerator was created.</param>
    private sealed class AsyncEnumeratorAdapter<T>(IEnumerator<T> enumerator, CancellationToken sourceToken, CancellationToken enumeratorToken) : IAsyncEnumerator<T>
    {
        /// <inheritdoc />
        public T Current => enumerator.Current;

        /// <inheritdoc />
        public ValueTask<bool> MoveNextAsync()
        {
            sourceToken.ThrowIfCancellationRequested();
            enumeratorToken.ThrowIfCancellationRequested();

            return new ValueTask<bool>(enumerator.MoveNext());
        }

        /// <inheritdoc />
        public ValueTask DisposeAsync()
        {
            enumerator.Dispose();
            return default;
        }
    }

    #endregion
}
