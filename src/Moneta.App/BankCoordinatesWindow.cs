using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.Exports;
using Moneta.Infrastructure.Storage;

namespace Moneta.App;

internal sealed class BankCoordinatesWindow : Window
{
    private readonly MainViewModel _model;
    private readonly Account _account;
    private readonly Func<Disclosure, string?>? _disclosureWarning;
    private readonly Dictionary<string, TextBox> _fields = [];
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 7, 0, 6) };

    internal BankCoordinatesWindow(MainViewModel model, Account account, bool readOnly = false, Func<Disclosure, string?>? disclosureWarning = null)
    {
        _model = model;
        _account = account;
        _disclosureWarning = disclosureWarning;
        ExportUi.Configure(this, "BankCoordinates.Title", 660, 760);
        var editor = new StackPanel();
        editor.Children.Add(new TextBlock { Text = account.Name, FontSize = 21, FontWeight = FontWeights.SemiBold });
        editor.Children.Add(ExportUi.Note("BankCoordinates.LocalOnly"));
        var data = account.Coordinates;
        (string Key, string? Value, int Limit)[] values =
        [
            ("Holder", account.Holder, 120), ("Bank", account.BankName, 120), ("Address", data?.BankAddress, 360),
            ("Iban", data?.Iban, 60), ("Bic", data?.Bic, 16), ("NationalAccount", data?.NationalAccount, 120),
            ("BankCode", data?.BankCode, 120), ("BranchCode", data?.BranchCode, 120), ("RibKey", data?.RibKey, 120),
            ("NationalIdentifier", data?.NationalIdentifier, 120)
        ];
        foreach (var (key, value, limit) in values)
        {
            var input = new TextBox { Text = value ?? "", MaxLength = limit, IsReadOnly = readOnly, TextWrapping = TextWrapping.Wrap };
            if (key == "Address") { input.AcceptsReturn = true; input.MinLines = 2; }
            _fields.Add(key, input);
            var row = new DockPanel();
            var copy = ExportUi.Button("BankCoordinates.Copy", (_, _) => Copy(input.Text));
            DockPanel.SetDock(copy, Dock.Right);
            copy.VerticalAlignment = VerticalAlignment.Bottom;
            row.Children.Add(copy);
            row.Children.Add(ExportUi.Field("BankCoordinates." + key, input));
            editor.Children.Add(row);
        }
        if (!string.IsNullOrWhiteSpace(account.BankReference))
            editor.Children.Add(ExportUi.Field("BankCoordinates.LegacyReference", new TextBox { Text = account.BankReference, IsReadOnly = true }));
        var buttons = new List<Button>();
        if (!readOnly)
        {
            buttons.Add(ExportUi.Button("BankCoordinates.Clear", Clear_Click));
            buttons.Add(ExportUi.Button("BankCoordinates.Stage", Save_Click, primary: true));
        }
        buttons.Add(ExportUi.Button("BankCoordinates.CopyAll", (_, _) => Try(() =>
            Copy(string.Join(Environment.NewLine, PrintableContent.CoordinateRows(ReadAccount(), L.Culture)
                .Select(row => $"{row[0]}  {row[1]}"))))));
        buttons.Add(ExportUi.Button("Export.PrintPreview", (_, _) => Try(() =>
        {
            if (!DisclosureGuard.Confirm(this, _disclosureWarning, Disclosure.BankDetails, Title)) return;
            new ExportPreviewWindow(PrintableContent.Coordinates(ReadAccount(), L.Culture),
                disclosureWarning: _disclosureWarning) { Owner = this }.ShowDialog();
        })));
        buttons.Add(ExportUi.Button("Common.Close", (_, _) => Close()));
        Content = ExportUi.Frame(new ScrollViewer { Content = editor, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, _status, null, buttons.ToArray());
    }

    private Account ReadAccount()
    {
        string Value(string key) => _fields[key].Text;
        return _account with
        {
            Holder = Value("Holder").Trim(),
            BankName = Value("Bank").Trim(),
            Coordinates = BankCoordinates.Normalize(new(Value("Iban"), Value("Bic"), Value("NationalAccount"),
                Value("BankCode"), Value("BranchCode"), Value("RibKey"), Value("Address"), Value("NationalIdentifier")))
        };
    }

    private void Save_Click(object sender, RoutedEventArgs args) => Try(() =>
    {
        var input = ReadAccount();
        _model.EditBankCoordinates(_account.Id, input.Holder, input.BankName, input.Coordinates);
        DialogResult = true;
    });

    private void Clear_Click(object sender, RoutedEventArgs args)
    {
        if (MonetaDialog.Show(this, L.Get("BankCoordinates.ConfirmClear"), Title,
            DialogButtons.ConfirmCancel, DialogKind.Confirmation) != DialogChoice.Confirm) return;
        foreach (var field in _fields.Values) field.Clear();
        _status.Text = L.Get("BankCoordinates.ClearPending");
    }

    private void Copy(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        if (!DisclosureGuard.Confirm(this, _disclosureWarning, Disclosure.Clipboard, Title))
            return;
        try { Clipboard.SetText(value); _status.Text = L.Get("BankCoordinates.Copied"); }
        catch (ExternalException) { _status.Text = L.Get("BankCoordinates.CopyFailed"); }
    }

    private void Try(Action action)
    {
        try { action(); }
        catch (Exception error) when (ExportUi.IsExportError(error)) { _status.Text = L.Diagnostic(error.Message); }
    }
}
