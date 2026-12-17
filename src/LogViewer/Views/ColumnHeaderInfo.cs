using LogViewer.Infrastructure;

namespace LogViewer.Views;

/// <summary>
/// Inhalt eines Spaltenkopfs: Titel plus Filterzustand. Liegt als <c>DataGridColumn.Header</c> an der Spalte,
/// damit die Kopf-Vorlage über <c>Content</c> darauf binden kann (DataGridColumnHeader.Column meldet keine Änderungen).
/// </summary>
public sealed class ColumnHeaderInfo : ObservableObject
{
    private bool isFilterable;
    private bool isActive;

    public ColumnHeaderInfo(string title, string key)
    {
        Title = title;
        Key = key;
    }

    public string Title { get; }
    /// <summary>Schlüssel für <see cref="Services.LogColumns"/>: Titel oder „prop:Name“.</summary>
    public string Key { get; }
    public bool IsFilterable { get => isFilterable; set => SetField(ref isFilterable, value); }
    public bool IsActive { get => isActive; set => SetField(ref isActive, value); }

    public override string ToString() => Title;
}
