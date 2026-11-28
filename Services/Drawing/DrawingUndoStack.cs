using System.Collections.Generic;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Services.Drawing;

public sealed class DrawingUndoStack
{
    private readonly Stack<DrawingDocument> _undo = new();
    private readonly Stack<DrawingDocument> _redo = new();
    private const int MaxDepth = 80;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public void PushBeforeChange(DrawingDocument current)
    {
        _undo.Push(current.Clone());
        while (_undo.Count > MaxDepth)
        {
            // remove oldest: rebuild
            var items = new List<DrawingDocument>(_undo);
            items.RemoveAt(items.Count - 1);
            _undo.Clear();
            for (int i = items.Count - 1; i >= 0; i--)
                _undo.Push(items[i]);
        }

        _redo.Clear();
    }

    public DrawingDocument? Undo(DrawingDocument current)
    {
        if (_undo.Count == 0) return null;
        _redo.Push(current.Clone());
        return _undo.Pop();
    }

    public DrawingDocument? Redo(DrawingDocument current)
    {
        if (_redo.Count == 0) return null;
        _undo.Push(current.Clone());
        return _redo.Pop();
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }
}
