// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using WinFormsNT.Designer.Protocol.Messages;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The designer options an IDE keeps and tells the server (<c>settings/changed</c>): the grid's size, whether
///  drags snap to it, and whether the code the designer writes is modern C#. Kept for the process, not stored: a document opened later starts with them, and the
///  IDE says them again to every server it starts.
/// </summary>
public sealed class DesignerPreferences
{
    /// <summary>
    ///  The smallest and largest grid size taken, in design units (the range of the IDEs' option); another one is
    ///  ignored. A size is rounded to a whole number: a keyboard move steps by whole units, and a drag snaps alike.
    /// </summary>
    public const double MinGridSize = 2, MaxGridSize = 200;

    private readonly Lock _lock = new();
    private GridSettings _grid = DocumentHost.Grid;
    private bool _modernCode = true;

    /// <summary>"Write modern C#": on unless the IDE turns it off.</summary>
    public bool ModernCode
    {
        get
        {
            lock (_lock)
            {
                return _modernCode;
            }
        }
    }

    /// <summary>The grid a document opens with.</summary>
    public GridSettings Grid
    {
        get
        {
            lock (_lock)
            {
                return _grid;
            }
        }
    }

    /// <summary>
    ///  Raised when an option changed, with the members that did (the others null): every session applies them to its
    ///  open documents.
    /// </summary>
    public event Action<SettingsChangedParams>? Changed;

    /// <summary>The members of <paramref name="settings"/> that can be taken (a grid size out of range is none).</summary>
    public static SettingsChangedParams Valid(SettingsChangedParams settings)
        => settings with { GridSize = settings.GridSize is { } size && double.IsFinite(size) && Math.Round(size, MidpointRounding.AwayFromZero) is >= MinGridSize and <= MaxGridSize and var whole ? whole : null };

    /// <summary>Takes the members given (null: unchanged) and tells the sessions which ones changed.</summary>
    public void Set(SettingsChangedParams settings)
    {
        SettingsChangedParams valid = Valid(settings), changed;
        lock (_lock)
        {
            changed = new SettingsChangedParams(
                valid.GridSize is { } size && size != _grid.Size ? size : null,
                valid.SnapToGrid is { } snap && snap != _grid.SnapToGrid ? snap : null,
                valid.ModernCode is { } modern && modern != _modernCode ? modern : null);
            _grid = new GridSettings(valid.GridSize ?? _grid.Size, valid.SnapToGrid ?? _grid.SnapToGrid);
            _modernCode = valid.ModernCode ?? _modernCode;

            // Told under the lock: two changes reach every session in the order they were taken. The handlers only
            // queue the work (each session applies it under its own edit gate).
            if (changed.GridSize is not null || changed.SnapToGrid is not null || changed.ModernCode is not null)
            {
                Changed?.Invoke(changed);
            }
        }
    }
}
