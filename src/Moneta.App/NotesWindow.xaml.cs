using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Input;

namespace Moneta.App;

public partial class NotesWindow : Window
{
    private readonly NotesStore _store;
    private string _saved;

    public NotesWindow(NotesStore? store = null)
    {
        _store = store ?? new NotesStore();
        InitializeComponent();
        try
        {
            _saved = _store.Load();
            Body.Text = _saved;
            StatusText.Text = L.Get("Notes.Loaded");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _saved = string.Empty;
            StatusText.Text = error.Message;
        }
        Body.TextChanged += (_, _) => UpdateDirty();
        Loaded += (_, _) => { Body.Focus(); Body.CaretIndex = Body.Text.Length; };
        Closing += Notes_Closing;
        UpdateDirty();
    }

    private bool Dirty => Body.Text != _saved;

    private void UpdateDirty()
    {
        StatusText.Text = Dirty ? L.Get("Notes.Unsaved") : L.Get("Notes.Loaded");
    }

    private bool Save()
    {
        try
        {
            _store.Save(Body.Text);
            _saved = Body.Text;
            UpdateDirty();
            StatusText.Text = L.Get("Notes.Saved");
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            StatusText.Text = error.Message;
            return false;
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e) => Save();

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            Save();
        }
    }

    private void Notes_Closing(object? sender, CancelEventArgs e)
    {
        if (!Dirty) return;
        var answer = MonetaDialog.Show(this, L.Get("Notes.UnsavedPrompt"), L.Get("Notes.Title"),
            DialogButtons.SaveDiscardCancel, DialogKind.Question);
        if (answer == DialogChoice.Cancel) { e.Cancel = true; return; }
        if (answer == DialogChoice.Yes && !Save()) e.Cancel = true;
    }
}
