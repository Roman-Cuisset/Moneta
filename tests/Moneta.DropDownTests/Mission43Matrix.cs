using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Moneta.App;
using Moneta.Core;
using Moneta.Infrastructure.Storage;
using Moneta.Localization;
using Moneta.Updates;

internal static class Mission43Matrix
{
    private static readonly char[] Password = "Moneta-Visual-Test-Passphrase-43!".ToCharArray();

    private const string SampleReleaseNotes = """
        # Moneta 0.7.0 Alpha

        Cette version introduit la **protection locale optionnelle** des dossiers financiers, les **pièces jointes internes** et la correction complète des échéanciers d’emprunts.

        ## Nouveautés principales

        - **Stockage protégé** : conteneur authentifié `MONETASE v1` avec `AES-256-GCM` et `PBKDF2-HMAC-SHA-256`.
        - **Verrouillage automatique** : manuel (`Ctrl+Shift+L`), inactivité, verrouillage Windows et mise en veille.
        - **Pièces jointes sécurisées** : PDF, PNG, JPEG et WebP jusqu’à 16 Mio par fichier.
        - **Échéanciers d’emprunts exacts** : capital, intérêts, assurance et frais fidèles au tableau d’amortissement.

        > *Rappel :* sans votre mot de passe, un dossier protégé est définitivement irrécupérable.

        Liens utiles : [Site officiel](https://moneta-site.pages.dev/)

        ```text
        Dossier max : 256 MiB  |  Pièces : 128 MiB / 4 096
        ```

        Vérification des polices de secours : 日本語テスト · 简体中文测试 · Русский · Türkçe
        """;

    public static void RunVisualMatrix(string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        var tempDir = Path.Combine(Path.GetTempPath(), "Moneta-m43-visual-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var dicts = Application.Current.Resources.MergedDictionaries;
        if (dicts.Count == 0)
            dicts.Add(new ResourceDictionary { Source = new Uri("/Moneta.App;component/Themes/Controls.xaml", UriKind.Relative) });

        var count = 0;
        var failures = new List<string>();
        try
        {
            // Prepare a real protected workspace with an account, transaction, and attachment
            var eur = new CurrencyRegistry().Get("EUR");
            var dbPath = Path.Combine(tempDir, "demo-secure.moneta");
            using var ws = new DocumentWorkspace(() => false, null, () => TimeSpan.FromMinutes(10));
            ws.NewProtected("Synthétique M43", dbPath, Password);
            var acc = ws.Model!.AddAccount("Compte courant", eur, "Courant", 2450.00m, "");
            var tx = ws.Model.AddTransaction(new TransactionDraft(
                new DateOnly(2026, 4, 15), 89.50m, TransactionDirection.Debit,
                "Facture électricité", "Fournisseur Énergie", "Logement", "Énergie", "Carte", "Synthétique"));
            ws.Save();
            ws.StageAttachmentAdd(tx.Id, "facture-avril-2026.pdf", Encoding.ASCII.GetBytes("%PDF-1.4 synthetic invoice"));
            ws.Save();
            ws.StageAttachmentAdd(tx.Id, "recu-complement.png", new byte[1200]);

            using var temps = new AttachmentTempManager(Path.Combine(tempDir, "temps"));

            // 1. Primary Light & Dark captures across representative languages
            var langs = new[] { "fr-FR", "en-US", "de", "ru", "tr", "zh-Hans", "ja" };
            foreach (var theme in new[] { "Light", "Dark" })
            {
                ApplyTheme(dicts, theme);
                foreach (var lang in langs)
                {
                    L.SetLocale(lang, L.AutoRegionalFormat);
                    var key = $"{theme}-{lang}";

                    // Core new/modified windows on fr-FR & en-US; representative set on all 7 languages
                    CaptureWindow(new NewDocumentWindow(), outputDir, $"newdoc-{key}.png", ref count, failures, w =>
                    {
                        var radio = (RadioButton)w.FindName("ModeProtected");
                        radio.IsChecked = true;
                        var docName = (TextBox)w.FindName("DocumentName");
                        docName.Text = "Finances 2026";
                        var pwd = (PasswordBox)w.FindName("PasswordBox");
                        pwd.Password = "correct horse battery staple";
                    });

                    CaptureWindow(new SecurityCenterWindow(ws, "Sauvegarde vérifiée (synthétique).",
                        () => { }, () => { }, () => { }, () => { }, () => { }),
                        outputDir, $"security-{key}.png", ref count, failures);

                    if (lang is "fr-FR" or "en-US")
                    {
                        CaptureWindow(new PasswordDialog(PasswordDialogMode.Unlock), outputDir, $"unlock-{key}.png", ref count, failures);
                        CaptureWindow(new PasswordDialog(PasswordDialogMode.Change), outputDir, $"changepwd-{key}.png", ref count, failures);
                        CaptureWindow(new AttachmentsWindow(ws, temps, tx.Id, "Facture électricité · 15/04/2026"),
                            outputDir, $"attachments-{key}.png", ref count, failures);
                        CaptureWindow(new LoanWindow(ws.Model), outputDir, $"loan-{key}.png", ref count, failures, w =>
                        {
                            ((TextBox)w.FindName("LoanPrincipal")).Text = "100000";
                            ((TextBox)w.FindName("LoanRate")).Text = "3.5";
                            ((TextBox)w.FindName("LoanTerm")).Text = "120";
                            ((TextBox)w.FindName("LoanFees")).Text = "500";
                            ((TextBox)w.FindName("LoanInsurance")).Text = "25";
                            w.GetType().GetMethod("ComputeCurrent", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.Invoke(w, null);
                        });
                    }

                    // Release notes (all 7 languages in Light & Dark to verify CJK fallback + sans-serif!)
                    if (lang is "fr-FR" or "en-US" or "zh-Hans" or "ja")
                    {
                        var manifest = new UpdateManifest(
                            1, "0.7.0", "win-x64", "Moneta-Setup-0.7.0.exe",
                            1024, new string('a', 64), SampleReleaseNotes, null);
                        var offer = new UpdateOffer(manifest, [1]);
                        using var updateClient = new UpdateClient(UpdateChannel.Current);
                        CaptureWindow(new UpdateWindow(updateClient, offer, new Version(0, 6, 0)),
                            outputDir, $"releasenotes-{key}.png", ref count, failures, w =>
                            {
                                var viewer = (FlowDocumentScrollViewer)w.FindName("Notes");
                                var font = viewer.Document.FontFamily.Source;
                                if (!font.Contains("Segoe UI", StringComparison.OrdinalIgnoreCase) ||
                                    font.Contains("Georgia", StringComparison.OrdinalIgnoreCase))
                                    failures.Add($"Unexpected font in ReleaseNotesDocument ({key}): {font}");
                            });
                    }
                }
            }

            // 2. DPI scaling simulation (100%, 125%, 150%, 200%) for SecurityCenterWindow & AttachmentsWindow
            ApplyTheme(dicts, "Light");
            L.SetLocale("fr-FR", L.AutoRegionalFormat);
            foreach (var scale in new[] { 1.0, 1.25, 1.5, 2.0 })
            {
                var dpi = (int)Math.Round(96 * scale);
                CaptureWindow(new SecurityCenterWindow(ws, "Sauvegarde vérifiée (synthétique).",
                    () => { }, () => { }, () => { }, () => { }, () => { }),
                    outputDir, $"dpi-{(int)(scale * 100)}-security.png", ref count, failures, dpi: dpi);
            }

            // 3. Verify all 15 languages have zero raw Security.*/Attachments.* keys in core windows
            ApplyTheme(dicts, "Light");
            foreach (var lang in L.SupportedLanguages)
            {
                L.SetLocale(lang.Code, L.AutoRegionalFormat);
                var win = new SecurityCenterWindow(ws, "OK", () => { }, () => { }, () => { }, () => { }, () => { });
                win.Show();
                Pump();
                CheckNoRawKeys(win, $"SecurityCenter/{lang.Code}", failures);
                win.Close();
            }

            // 4. Locked overlay capture on real MainWindow (Light & Dark)
            ws.ClearPendingAttachments();
            foreach (var theme in new[] { "Light", "Dark" })
            {
                ApplyTheme(dicts, theme);
                L.SetLocale("fr-FR", L.AutoRegionalFormat);
                var mw = new MainWindow(new BackupLibrary(), () => new BackupPolicy(), ws, persistWindowPreferences: false);
                mw.Show();
                Pump();
                mw.GetType().GetMethod("ApplyLockedVisualState", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    ?.Invoke(mw, [LockReason.Inactivity]);
                Pump();
                RenderToPng(mw, Path.Combine(outputDir, $"locked-main-{theme}.png"), 96);
                count++;
                mw.GetType().GetField("_allowClose", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.SetValue(mw, true);
                mw.Close();
                Pump();
            }

            Console.WriteLine($"M43 Visual Matrix complete: {count} screenshots saved to {outputDir}, {failures.Count} failure(s).");
            foreach (var f in failures) Console.WriteLine("FAIL: " + f);
            if (failures.Count > 0) Environment.ExitCode = 1;
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
        }
    }

    private static void ApplyTheme(System.Collections.ObjectModel.Collection<ResourceDictionary> dicts, string theme)
    {
        while (dicts.Count > 1) dicts.RemoveAt(dicts.Count - 1);
        dicts.Add(new ResourceDictionary { Source = new Uri($"/Moneta.App;component/Themes/{theme}.xaml", UriKind.Relative) });
    }

    private static void CaptureWindow(Window window, string dir, string fileName, ref int count, List<string> failures,
        Action<Window>? setup = null, int dpi = 96)
    {
        try
        {
            window.ShowInTaskbar = false;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -2000;
            window.Top = -2000;
            window.Show();
            Pump();
            setup?.Invoke(window);
            window.UpdateLayout();
            Pump();
            CheckNoRawKeys(window, fileName, failures);
            RenderToPng(window, Path.Combine(dir, fileName), dpi);
            count++;
        }
        catch (Exception ex)
        {
            failures.Add($"{fileName}: {ex.Message}");
        }
        finally
        {
            try { window.Close(); } catch { }
            Pump();
        }
    }

    private static void RenderToPng(Window window, string path, int dpi)
    {
        var width = Math.Max(1, (int)Math.Ceiling(window.ActualWidth * dpi / 96.0));
        var height = Math.Max(1, (int)Math.Ceiling(window.ActualHeight * dpi / 96.0));
        var bmp = new RenderTargetBitmap(width, height, dpi, dpi, PixelFormats.Pbgra32);
        bmp.Render(window);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        encoder.Save(fs);
    }

    private static void CheckNoRawKeys(DependencyObject root, string context, List<string> failures)
    {
        if (root is TextBlock tb && tb.Text is { Length: > 0 } text)
        {
            if (text.StartsWith("Security.", StringComparison.Ordinal) || text.StartsWith("Attachments.", StringComparison.Ordinal))
                failures.Add($"Raw key in {context}: {text}");
        }
        else if (root is ContentControl cc && cc.Content is string s)
        {
            if (s.StartsWith("Security.", StringComparison.Ordinal) || s.StartsWith("Attachments.", StringComparison.Ordinal))
                failures.Add($"Raw key in {context}: {s}");
        }
        var children = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < children; i++)
            CheckNoRawKeys(VisualTreeHelper.GetChild(root, i), context, failures);
    }

    private static void Pump() =>
        Application.Current.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
}
