using System.Diagnostics.CodeAnalysis;
using HeadlessTextBox.Formatting;
using JetBrains.Annotations;

namespace HeadlessTextBox.Compositing.Storage;

public class FormatStorage
{
    private FormatTree _formatTree;

    
    public int Length => _formatTree.Length;
    

    public FormatStorage()
    {
        _formatTree = FormatTree.Empty;
    }
    
    public FormatStorage(FormatTree formatTree)
    {
        ArgumentNullException.ThrowIfNull(formatTree);
        _formatTree = formatTree;
    }
    
    [MustDisposeResource]
    public FormatEnumerator GetEnumerator() => new(_formatTree);

    [MustDisposeResource]
    public FormatEnumerator SliceEnumerate(int start, int length) => new(_formatTree, start, length);

    [MustDisposeResource]
    public FormatTree.NodeEnumerator SliceEnumeratePieces(int start, int length) => _formatTree.SliceEnumerate(start, length);

    public bool TryGetFormatAt(int index, [NotNullWhen(true)] out IFormat? format)
    {
        if (index < 0 || index > Length)
            throw new ArgumentOutOfRangeException(nameof(index));

        if (Length == 0)
        {
            format = null;
            return false;
        }

        format = _formatTree.Locate(index).Value.Format;
        return true;
    }
    
    
    public IFormat Extend(int position, int length)
    {
        (_formatTree, var format) = _formatTree.Extend(position, length);
        return format;
    }
    
    public void Insert(int position, int length, IFormat format)
    {
        var piece = new FormatPiece(format, length);
        _formatTree = _formatTree.Insert(position, piece);
    }
    
    public void Remove(int position, int length)
    {
        _formatTree = _formatTree.Remove(position, length);
    }

    public void Change(int position, int length, IFormat format)
    {
        _formatTree = _formatTree.Change(position, length, format);
    }
    
    
    public ref struct FormatEnumerator
    {
        private int _remaining;
        private FormatTree.NodeEnumerator _pieceEnumerator;
        
        
        public IFormat Current => _pieceEnumerator.Current.Format;
    
    
        public FormatEnumerator(
            FormatTree tree,
            int start = 0, 
            int length = -1)
        {
            _pieceEnumerator = tree.SliceEnumerate(start, length);
            _remaining = 0;
        }
    
    
        // Intentionally omit GetEnumerator() => this: foreach copies value-type enumerators
        // and disposes the copy, risking double-return of the underlying pooled NodeEnumerator buffer.
        public bool MoveNext()
        {
            if (_remaining > 0)
            {
                _remaining--;
                return true;
            }

            if (!_pieceEnumerator.MoveNext())
                return false;
            
            _remaining = _pieceEnumerator.Current.Length - 1;
            return true;
        }
    
    
        public void Dispose() => _pieceEnumerator.Dispose();
    }
}