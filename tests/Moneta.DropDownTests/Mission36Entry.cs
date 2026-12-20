using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Moneta.App;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Localization;

internal static partial class Program
{
    private static void ExerciseRepeatedEntry(string theme)
    {
        foreach (var language in new[] { L.French, L.English })
        {
            L.SetLanguage(language);
            var directory = Directory.CreateTempSubdirectory("moneta-entry-");
            var path = Path.Combine(directory.FullName, "synthetic.moneta");
            try { ExerciseEntryForms(path, theme, language); }
            finally
            {
                foreach (var file in directory.EnumerateFiles()) file.Delete();
                directory.Delete();
            }
        }
        if (theme == "Light") ExerciseLargeReferenceList();
    }

    private static void ExerciseEntryForms(string path, string theme, string language)
    {
        Console.WriteLine($"Testing Mission36 {theme} {language}");
        using var workspace = new DocumentWorkspace();
        workspace.New("Qualification synthétique");
        var model = workspace.Model!;
        var eur = model.CurrencyChoicesForNewUse().First(currency => currency.Code == "EUR");
        model.AddAccount("Compte fictif", eur, null, 0m, null);
        var method = model.AddReference(ReferenceKind.PaymentMethod, "Carte");
        model.AddReference(ReferenceKind.PaymentMethod, "Carte virtuelle");
        model.AddReference(ReferenceKind.PaymentMethod, "Chèque");
        model.AddReference(ReferenceKind.PaymentMethod, "Prélèvement");
        model.AddReference(ReferenceKind.PaymentMethod, "Autre carte");
        var payee = model.AddReference(ReferenceKind.Payee, "Épicerie");
        var root = model.AddReference(ReferenceKind.Category, "Courses");
        var child = model.AddReference(ReferenceKind.Category, "Fruits", root);
        var other = model.AddReference(ReferenceKind.Category, "Loisirs");
        model.AddReference(ReferenceKind.Category, "Livres", other);
        model.AddReference(ReferenceKind.Category, "Sans enfant");
        workspace.Save(path);

        var bar = new QuickEntry();
        bar.SetDocument(model);
        var window = new Window { Content = bar, Width = 1040, Height = 350 };
        window.Show();
        window.Activate();
        Pump();
        try
        {
            var boxes = ReferenceFields(bar, "EntryMode");
            var amount = Field<TextBox>(bar, "EntryAmount");
            CheckSuggestionEditing(boxes[0], amount, model);
            for (var i = 0; i < 10; i++)
            {
                if (i == 0) CheckDependentLists(boxes, quick: true);
                amount.Text = "12";
                FillReferences(boxes, i, model);
                RequireEntry(model.PendingChanges.Count == i, "Selecting references staged a quick entry");
                PressEntryKey(amount, Key.Enter);
                RequireEntry(model.PendingChanges.Count == i + 1, Field<TextBlock>(bar, "ErrorText").Text);
                RequireEntry(boxes.All(box => box.SelectedItem is null && box.SelectedValue is null && box.Text.Length == 0 &&
                    !box.IsDropDownOpen && Editor(box).Text.Length == 0) &&
                    !boxes[3].IsEnabled && amount.Text.Length == 0 && !bar.HasUnvalidatedInput,
                    "The quick entry kept text, selection, open popup, or pending input after Add");
            }
        }
        finally { window.Close(); }
        Console.WriteLine("Quick entry: 10 drafts verified");

        for (var i = 0; i < 10; i++)
        {
            var detail = new TransactionWindow(model);
            RunEntryDialog(detail, () =>
            {
                var boxes = ReferenceFields(detail, "EntryPaymentMode");
                RequireEntry(boxes.All(box => box.Text == "" && box.SelectedItem is null), "Detailed entry retained references");
                if (i == 0) CheckDependentLists(boxes, quick: false);
                Field<TextBox>(detail, "EntryLabel").Text = "Saisie détaillée";
                Field<TextBox>(detail, "EntryAmount").Text = "12";
                FillReferences(boxes, i, model);
                RequireEntry(model.PendingChanges.Count == 10 + i, "Selecting references validated the detailed form");
                Field<Button>(detail, "ConfirmTransaction").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            });
            RequireEntry(model.PendingChanges.Count == 11 + i, "Detailed form did not add its operation");
        }

        bool HasReferences(Transaction row) =>
            row.PaymentMethodId == method && row.PayeeId == payee && row.CategoryId == root &&
            row.SubcategoryId == child && row.PaymentMode == "Carte" && row.Payee.Name == "Épicerie" &&
            row.Category.Name == "Courses" && row.Category.Subcategory == "Fruits" &&
            row.Amount == 12m && row.Currency.Code == "EUR" && row.Direction == TransactionDirection.Debit;

        RequireEntry(model.PendingChanges.Count == 20 && model.PendingChanges.All(change => HasReferences(change.Value)),
            "A draft lost a reference ID, name or native amount");
        RequireEntry(model.UndoDraft() && model.PendingChanges.Count == 19 &&
            model.RedoDraft() && model.PendingChanges.Count == 20, "Draft undo/redo failed");
        workspace.Save();
        Console.WriteLine("Detailed entry: 10 drafts verified and saved");

        var schedule = new ScheduleEditorWindow(model);
        RunEntryDialog(schedule, () =>
        {
            var boxes = new[] { "Method", "Payee", "Category", "Subcategory" }
                .Select(name => Field<ReferenceComboBox>(schedule, name)).ToArray();
            FillReferences(boxes, 2, model);
            Field<TextBox>(schedule, "LabelText").Text = "Échéance fictive";
            Field<TextBox>(schedule, "Amount").Text = "12";
            Field<Button>(schedule, "Accept").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        });
        RequireEntry(schedule.Terms is { Method: "Carte", Payee: "Épicerie", Category: "Courses", Subcategory: "Fruits" },
            "The schedule did not collect the references");
        CheckSearchReferenceReset(model, path);

        var refresh = new QuickEntry();
        refresh.SetDocument(model);
        var host = new Window { Content = refresh, Width = 1040, Height = 350 };
        host.Show();
        host.Activate();
        Pump();
        try
        {
            var box = Field<ReferenceComboBox>(refresh, "EntryMode");
            SelectWithMouse(box, "Carte");
            model.RenameReference(ReferenceKind.PaymentMethod, method, "Carte physique");
            refresh.RefreshSuggestions();
            RequireEntry(box.SelectedItem is EntryReference renamed && renamed.Id == method &&
                box.Text == "Carte physique" && !Names(box).Contains("Carte"), "Renamed reference left a stale selection");
            var removable = model.AddReference(ReferenceKind.PaymentMethod, "À retirer");
            refresh.RefreshSuggestions();
            SelectWithMouse(box, "À retirer");
            model.DeleteReference(ReferenceKind.PaymentMethod, removable);
            refresh.RefreshSuggestions();
            RequireEntry(box.Text == "" && box.SelectedItem is null && !Names(box).Contains("À retirer"),
                "Deleted reference left a stale selection");
        }
        finally { host.Close(); }
        CheckNumberingReferenceReset(model, eur);

        workspace.New("Autre dossier synthétique");
        workspace.Open(path);
        var saved = workspace.Model!.Rows.Select(row => row.Transaction).ToArray();
        RequireEntry(saved.Length == 20 && saved.All(HasReferences), "A reopened SQLite row lost a reference or native amount");

        Console.WriteLine($"PASS Mission36 {theme} {language}: 10 quick + 10 detailed, SQLite IDs/amounts, schedule, search and reference refresh");
    }

    private static void CheckSearchReferenceReset(MainViewModel model, string path)
    {
        var search = new LedgerSearchWindow(path, model.CaptureDocument(), _ => Task.FromResult(false),
            () => (model.SelectedAccountId, model.SelectedAccount?.DisplayName));
        Field<Expander>(search, "Advanced").IsExpanded = true;
        search.Show();
        Pump();
        try
        {
            var boxes = new[] { "Payee", "Category", "Subcategory", "Method" }
                .Select(name => Field<ComboBox>(search, name)).ToArray();
            var names = new[] { "Épicerie", "Courses", "Courses › Fruits", "Carte" };
            for (var field = 0; field < boxes.Length; field++)
            {
                var box = boxes[field];
                for (var i = 0; i < box.Items.Count; i++)
                {
                    box.SelectedIndex = i;
                    if (box.Text == names[field]) break;
                }
            }
            var selections = boxes.Select(box => box.SelectedItem).ToArray();
            RequireEntry(boxes.Select(box => box.Text).SequenceEqual(names), "Could not select the search references");
            var apply = Field<Button>(search, "ApplySearch");
            search.Dispatcher.Invoke(() => apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)), DispatcherPriority.Input);
            var clock = Stopwatch.StartNew();
            var results = Field<DataGrid>(search, "Results");
            while (results.Items.Count != 20 && clock.Elapsed < TimeSpan.FromSeconds(10)) Pump();
            RequireEntry(results.Items.Count == 20, "The selected subcategory did not filter by its ID");

            var clear = search.Dispatcher.Invoke(search.ClearAsync, DispatcherPriority.Input);
            RequireEntry(boxes.All(box => box.Text.Length == 0 && box.SelectedItem is null), "Search reset kept a selection");
            for (var i = 0; i < boxes.Length; i++) boxes[i].SelectedItem = selections[i];
            RequireEntry(boxes.Select(box => box.Text).SequenceEqual(names), "Same references could not be reselected after clearing the search");
            clock.Restart();
            while (!clear.IsCompleted && clock.Elapsed < TimeSpan.FromSeconds(10)) Pump();
            RequireEntry(clear.IsCompletedSuccessfully, "Search clear did not finish");
        }
        finally { search.Close(); }
    }

    private static void CheckNumberingReferenceReset(MainViewModel model, Currency currency)
    {
        model.AddAccount("Deuxième compte fictif", currency, null, 0m, null);
        var dialog = new CheckNumberingWindow(model);
        dialog.Show();
        Pump();
        try
        {
            var accounts = Field<ComboBox>(dialog, "AccountBox");
            var method = Field<ComboBox>(dialog, "MethodBox");
            method.SelectedItem = "Carte physique";
            RequireEntry(method.Text == "Carte physique", "Cheque settings could not select the payment method");
            accounts.SelectedIndex = (accounts.SelectedIndex + 1) % accounts.Items.Count;
            RequireEntry(method.SelectedItem is null && method.Text == "Chèque", "Account switch kept a stale cheque method selection");
            method.SelectedItem = "Carte physique";
            RequireEntry(method.Text == "Carte physique", "Cheque settings could not reselect the payment method");
        }
        finally { dialog.Close(); }
    }

    private static ReferenceComboBox[] ReferenceFields(FrameworkElement form, string methodName) =>
        new[] { methodName, "EntryPayee", "EntryCategory", "EntrySubcategory" }
            .Select(name => Field<ReferenceComboBox>(form, name)).ToArray();

    private static void CheckDependentLists(ReferenceComboBox[] boxes, bool quick)
    {
        SelectWithMouse(boxes[2], "Courses");
        SelectWithMouse(boxes[3], "Fruits");
        SelectWithMouse(boxes[2], "Loisirs");
        RequireEntry(boxes[3].Text == "" && boxes[3].SelectedItem is null && Names(boxes[3]).SequenceEqual(["Livres"]),
            "Changing category kept the previous child");
        SelectWithMouse(boxes[2], "Sans enfant");
        RequireEntry(boxes[3].Items.Count == 0 && boxes[3].IsEnabled != quick, "Incorrect state with no children");
        if (!quick)
        {
            ClickArrow(boxes[3], 10);
            RequireEntry(!boxes[3].IsDropDownOpen, "An empty child popup opened");
        }
    }

    private static void CheckSuggestionEditing(ReferenceComboBox method, TextBox amount, MainViewModel model)
    {
        TypeIn(method, "C");
        RequireEntry(method.IsDropDownOpen && method.SelectedItem is null && method.Text == "C" &&
            Names(method).SequenceEqual(["Carte", "Carte virtuelle", "Chèque", "Autre carte"]), "Prefix ranking");
        TypeIn(method, "h", append: true);
        RequireEntry(Names(method).SequenceEqual(["Chèque"]), "Progressive matching");
        Editor(method).Undo();
        Pump();
        RequireEntry(method.Text == "C" && Names(method).Count() == 4, "Text undo changed when suggestions refreshed");
        Editor(method).Redo();
        Pump();
        RequireEntry(method.Text == "Ch" && Names(method).SequenceEqual(["Chèque"]), "Text redo did not refresh suggestions");
        PressEntryKey(Editor(method), Key.Enter);
        RequireEntry(method.Text == "Ch" && method.SelectedItem is null && model.PendingChanges.Count == 0,
            "Enter without a highlighted suggestion must not commit a reference or operation");

        TypeIn(method, "CHE");
        RequireEntry(Names(method).SequenceEqual(["Chèque"]), "Unaccented/case-insensitive match");
        PressEntryKey(Editor(method), Key.Down);
        RequireEntry(method.SelectedItem is null && method.Text == "CHE", "Arrows committed the highlighted suggestion");
        RequireEntry(method.IsDropDownOpen, "The popup closed before Escape");
        PressEntryKey(Editor(method), Key.Escape);
        RequireEntry(method.Text == "CHE" && !method.IsDropDownOpen && method.SelectedItem is null, "Escape committed a suggestion");

        TypeIn(method, "CA");
        PressEntryKey(Editor(method), Key.Tab);
        RequireEntry(method.Text == "CA" && !method.IsDropDownOpen && method.SelectedItem is null, "Tab committed a suggestion");
        TypeIn(method, "aucun-résultat");
        RequireEntry(!method.IsDropDownOpen && method.Text == "aucun-résultat", "Unmatched text produced an empty popup");
        PressEntryKey(Editor(method), Key.Down);
        RequireEntry(method.SelectedItem is null && method.Text == "aucun-résultat", "Down selected an unrelated reference");
        amount.Text = "12";
        PressEntryKey(Editor(method), Key.Enter);
        RequireEntry(model.PendingChanges.Count == 0, "Enter on an empty suggestion set created a reference");
        SelectWithMouse(method, "Prélèvement");
        SelectWithMouse(method, "Carte");
    }

    private static void FillReferences(ReferenceComboBox[] boxes, int cycle, MainViewModel model)
    {
        var count = model.PendingChanges.Count;
        var values = new[] { "Carte", "Épicerie", "Courses", "Fruits" };
        var prefixes = new[] { "Ca", "epi", "cou", "fru" };
        for (var i = 0; i < boxes.Length; i++)
        {
            var box = boxes[i];
            var value = values[i];
            switch (cycle % 4)
            {
                case 0:
                    SelectWithMouse(box, value);
                    break;
                case 1:
                    Editor(box).Focus();
                    PressEntryKey(Editor(box), Key.F4);
                    SelectWithKeyboard(box, value);
                    break;
                case 2:
                    TypeIn(box, prefixes[i]);
                    RequireEntry(box.IsDropDownOpen && box.SelectedItem is null, "Suggestion did not open unselected");
                    SelectWithKeyboard(box, value);
                    break;
                case 3:
                    TypeIn(box, prefixes[i]);
                    RequireEntry(box.IsDropDownOpen && box.SelectedItem is null, "Suggestion did not open for mouse input");
                    SelectWithMouse(box, value);
                    break;
            }
            RequireEntry(model.PendingChanges.Count == count, "Accepting a suggestion added the operation");
            RequireEntry(box.Text == value && box.SelectedItem is EntryReference { Name: var selected } && selected == value,
                $"Expected {value} in {box.Name}, got {box.Text}");
        }
    }

    private static void SelectWithKeyboard(ComboBox box, string value)
    {
        RequireEntry(box.IsDropDownOpen, "Keyboard selection requires an open list");
        var index = Array.IndexOf(Names(box).ToArray(), value);
        RequireEntry(index >= 0, $"Missing {value} from {box.Name}");
        for (var i = 0; i <= index; i++) PressEntryKey(Editor(box), Key.Down);
        PressEntryKey(Editor(box), Key.Enter);
    }

    private static void ExerciseLargeReferenceList()
    {
        var picker = new ReferenceComboBox { IsEditable = true, IsTextSearchEnabled = false, Width = 260 };
        picker.SetReferences(Enumerable.Range(0, 10_000)
            .Select(i => new EntryReference(Guid.NewGuid(), $"Référence {i:D5}")), "");
        var window = new Window { Content = picker, Width = 600, Height = 400 };
        window.Show();
        window.Activate();
        Pump();
        try
        {
            TypeIn(picker, "reference");
            RequireEntry(picker.Items.Count == 10_000 && picker.IsDropDownOpen, "The large result set was truncated");
            var elapsed = Stopwatch.StartNew();
            TypeIn(picker, "09999", append: false);
            elapsed.Stop();
            RequireEntry(Names(picker).SequenceEqual(["Référence 09999"]), "Last item in the large catalogue was not found");
            SelectWithKeyboard(picker, "Référence 09999");
            RequireEntry(picker.Text == "Référence 09999", "The last catalogue item was not selectable");
            Console.WriteLine($"PASS Mission36: 10,000 synthetic references, narrowed WPF results in {elapsed.ElapsedMilliseconds} ms");
        }
        finally { window.Close(); }
    }

    private static void SelectWithMouse(ComboBox box, string value)
    {
        if (!box.IsDropDownOpen)
        {
            Editor(box).Focus();
            ClickArrow(box, 10);
        }
        var popup = (Popup)box.Template.FindName("PART_Popup", box);
        var index = Array.IndexOf(Names(box).ToArray(), value);
        RequireEntry(index >= 0 && popup.IsOpen, $"Missing popup item {value} in {box.Name}");
        var item = (ComboBoxItem)box.ItemContainerGenerator.ContainerFromIndex(index);
        var target = popup.Child.InputHitTest(item.TranslatePoint(
            new Point(item.ActualWidth / 2, item.ActualHeight / 2), popup.Child));
        target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = Mouse.MouseUpEvent });
        Pump();
        RequireEntry(box.Text == value && !box.IsDropDownOpen, $"Mouse selection of {value} failed");
    }

    private static void TypeIn(ComboBox box, string text, bool append = false)
    {
        var editor = Editor(box);
        editor.Focus();
        if (append) editor.Select(editor.Text.Length, 0);
        else editor.SelectAll();
        editor.SelectedText = text;
        editor.Select(editor.Text.Length, 0);
        Pump();
    }

    private static void PressEntryKey(UIElement target, Key key)
    {
        target.Focus();
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target),
            Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        target.RaiseEvent(args);
        if (!args.Handled)
        {
            args.RoutedEvent = Keyboard.KeyDownEvent;
            target.RaiseEvent(args);
        }
        Pump();
    }

    private static IEnumerable<string> Names(ComboBox box) => box.Items.Cast<EntryReference>().Select(item => item.Name);
    private static TextBox Editor(ComboBox box) => (TextBox)box.Template.FindName("PART_EditableTextBox", box);
    private static T Field<T>(FrameworkElement form, string name) where T : FrameworkElement => (T)form.FindName(name);

    private static void RunEntryDialog(Window window, Action test)
    {
        Exception? error = null;
        window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            try { test(); }
            catch (Exception failure) { error = failure; }
            finally { if (window.IsVisible) window.Close(); }
        });
        var result = window.ShowDialog();
        if (error is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        RequireEntry(result == true, $"The entry dialog {window.GetType().Name} did not validate");
    }

    private static void RequireEntry(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
