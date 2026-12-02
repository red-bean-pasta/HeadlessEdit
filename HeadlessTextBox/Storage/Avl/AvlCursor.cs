using System.Buffers;
using HeadlessTextBox.Utils;
using JetBrains.Annotations;

namespace HeadlessTextBox.Storage.Avl;

/// <summary>
/// Non-allocating in-order traversal cursor over <see cref="AvlNode{T, TSummary}"/> backed by <see cref="ArrayPool{T}.Shared"/>.
/// </summary>
[MustDisposeResource]
public ref struct AvlCursor<T, TSummary>
{
    private AvlNode<T, TSummary>[]? _paths;
    private int _depth;
    private bool _started;

    // Intentionally omit GetEnumerator() => this: foreach copies value-type enumerators
    // by value and disposes the copy, double-returning the pooled _paths buffer when
    // combined with using. Callers must iterate with `using` + `while (MoveNext())`.

    public AvlNode<T, TSummary> CurrentNode
    {
        get
        {
            if (!_started || _depth <= 0 || _paths is null)
                throw new InvalidOperationException("Enumerator is not positioned on a valid element.");

            return _paths[_depth - 1];
        }
    }

    public T Current => CurrentNode.Value;

    public static AvlCursor<T, TSummary> FromStart(AvlNode<T, TSummary>? root)
    {
        if (root is null)
            return default;

        var cursor = CreateForSeek(root.Depth);
        cursor.MoveToLeftmost(root);
        return cursor;
    }

    public static AvlCursor<T, TSummary> CreateForSeek(int maxDepth)
    {
        if (maxDepth <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxDepth), "Tree depth must be positive.");

        return new AvlCursor<T, TSummary>
        {
            _paths = ArrayPool<AvlNode<T, TSummary>>.Shared.Rent(maxDepth),
            _depth = 0,
            _started = false
        };
    }

    public void DescendLeft(AvlNode<T, TSummary> node)
    {
        ArgumentNullException.ThrowIfNull(node);
        Push(node);
    }

    public void DescendRight()
    {
        // Parent is already visited before descending right, so nothing is pushed onto the stack.
    }

    public void StopHere(AvlNode<T, TSummary> node)
    {
        ArgumentNullException.ThrowIfNull(node);
        Push(node);
    }

    public bool MoveNext()
    {
        if (!_started)
        {
            _started = true;
            return _depth > 0;
        }

        if (_depth <= 0)
            return false;

        var right = _paths![_depth - 1].Right;
        _depth--;

        if (right is not null)
            MoveToLeftmost(right);

        return _depth > 0;
    }

    // Only Dispose returns _paths to ArrayPool; Reset keeps _paths owned until Dispose so a
    // value-type copy made by a caller cannot observe a mid-loop return and double-return it.
    internal void Reset()
    {
        _depth = 0;
        _started = false;
    }

    public void Dispose()
    {
        _depth = 0;
        _started = false;
        var paths = _paths;
        if (paths is not null)
        {
            _paths = null;
            ArrayPool<AvlNode<T, TSummary>>.Shared.Return(paths, clearArray: true);
        }
    }

    private void MoveToLeftmost(AvlNode<T, TSummary> node)
    {
        var current = (AvlNode<T, TSummary>?)node;
        while (current is not null)
        {
            Push(current);
            current = current.Left;
        }
    }

    private void Push(AvlNode<T, TSummary> node)
    {
        AssertException.ThrowIf(
            _paths is null || _depth >= _paths.Length,
            "AvlCursor path stack exceeded rented tree depth.");

        _paths![_depth++] = node;
    }
}
