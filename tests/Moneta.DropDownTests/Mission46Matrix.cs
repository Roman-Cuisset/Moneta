using System.IO;
using Moneta.App;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Localization;

internal static class Mission46Matrix
{
    internal static void Run(string theme, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var language in new[] { L.French, "de", "ja", "zh-Hans" })
        {
            L.SetLanguage(language);
            var account = new Account(Guid.NewGuid(), "Compte fictif", new CurrencyRegistry().Get("EUR"), 0);
            var category = new LedgerCategory(Guid.NewGuid(), "Maison");
            var child = new LedgerCategory(Guid.NewGuid(), "Énergie", category.Id);
            var memo = new ExtraFieldDefinition(Guid.NewGuid(), "Référence", ExtraFieldKind.Text);
            var fraction = new ExtraFieldDefinition(Guid.NewGuid(), "Proportion", ExtraFieldKind.Number);
            var check = new ExtraFieldDefinition(Guid.NewGuid(), "Vérification", ExtraFieldKind.Boolean);
            var payee = new LedgerPayee(Guid.NewGuid(), "Fournisseur fictif");
            var document = FinancialDocument.New("Dossier fictif") with
            {
                Accounts = [account], Categories = [category, child, new(Guid.NewGuid(), "Transport")],
                Payees = [payee], ExtraFieldDefinitions = [memo, fraction, check], SelectedAccountId = account.Id
            };
            var model = new MainViewModel(document);
            var draft = new TransactionDraft(DateOnly.FromDateTime(DateTime.Today), 12.5m, TransactionDirection.Debit,
                "Facture fictive", payee.Name, category.Name, child.Name)
            {
                ExtraValues = ExtraFields.Encode(new Dictionary<Guid, string> { [memo.Id] = "ABC-12", [fraction.Id] = "0.25", [check.Id] = "true" }),
                ReplacesExtraValues = true
            };
            model.SavePayeeTemplate(null, draft, includeAmount: true);
            var (prefill, includeAmount) = model.PayeeTemplateDraft(model.Schedules.Single().Id, draft.Date);
            var entry = new TransactionWindow(model);
            entry.Prefill(prefill, includeAmount);
            entry.EditExtraFields();
            Mission33BMatrix.Capture(entry, "Transaction", theme, language, destination, "46");
            Mission33BMatrix.Capture(new ExtraFieldsWindow(model), "Definitions", theme, language, destination, "46");
            Mission33BMatrix.Capture(new ReferencesWindow(model), "Categories", theme, language, destination, "46");
            var preview = model.PreviewCategoryText("Maison\n\tÉnergie\n\tEntretien");
            var review = new AdvancedWindow(L.Get("CategoriesText.Import"));
            review.ConfirmRows(preview.Lines, () => model.ApplyCategoryText(preview));
            Mission33BMatrix.Capture(review, "CategoryPreview", theme, language, destination, "46");
        }
    }
}
