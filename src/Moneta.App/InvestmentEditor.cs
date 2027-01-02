using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Moneta.Core;
using Moneta.Core.Presentation;
using Choice = Moneta.App.InvestmentsWindow.InvestmentChoice;

namespace Moneta.App;

internal sealed class InvestmentEditor : DockPanel
{
    private readonly InvestmentsWindow _owner;
    private readonly MainViewModel _model;
    private readonly Guid? _portfolioId;
    private readonly Guid? _tradeAsset;
    private readonly Guid? _quoteAsset;
    private readonly Dictionary<string, Control> _fields = [];
    private readonly Dictionary<string, Grid> _rows = [];
    private readonly StackPanel _body = new() { MaxWidth = 680, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly WrapPanel _actions = new() { HorizontalAlignment = HorizontalAlignment.Right };
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, Margin = new(2, 5, 2, 5) };
    private readonly TextBlock _tradeTotals = new() { TextWrapping = TextWrapping.Wrap };
    private readonly CancellationTokenSource _cancellation = new();
    private readonly Guid _id;
    private ComboBox? _cash;
    private Button? _findCash;
    private Button? _findFx;
    private bool _restoring;
    private InvestmentBook Book => _model.Investments;
    internal string Mode { get; }
    internal Guid? TargetId { get; }
    private static string K(string name) => L.Get("Investments." + name);
    private static CultureInfo Format => L.FormatCulture;

    internal InvestmentEditor(InvestmentsWindow owner, MainViewModel model, string mode, Guid? target, Guid? portfolio,
        Guid? tradeAsset, Guid? quoteAsset, Dictionary<string, string?>? restored)
    {
        _owner = owner;
        _model = model;
        _portfolioId = portfolio;
        _tradeAsset = tradeAsset;
        _quoteAsset = quoteAsset;
        Mode = mode;
        TargetId = target;
        _id = target ?? (Guid.TryParse(restored?.GetValueOrDefault("editorId"), out var id) ? id : Guid.NewGuid());
        var heading = new TextBlock { Text = K(mode switch
        {
            "portfolios" => "Portfolios", "assets" => "Assets", "portfolio" => "Portfolio", "asset" => "Asset",
            "trade" => "Trades", _ => "Quotes"
        }), Margin = new(0, 0, 0, 8) };
        heading.SetResourceReference(StyleProperty, "SectionHeading");
        SetDock(heading, Dock.Top);
        Children.Add(heading);
        SetDock(_actions, Dock.Bottom);
        Children.Add(_actions);
        _message.SetResourceReference(TextBlock.ForegroundProperty, "WarningBrush");
        AutomationProperties.SetLiveSetting(_message, AutomationLiveSetting.Polite);
        SetDock(_message, Dock.Bottom);
        Children.Add(_message);
        var card = new Border { Padding = new Thickness(12), MaxWidth = 860,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var frame = new DockPanel();
        if (mode == "trade")
        {
            _tradeTotals.SetResourceReference(StyleProperty, "BodyMuted");
            var totals = new Border { Child = _tradeTotals, Padding = new Thickness(12), Margin = new Thickness(16, 0, 0, 0),
                Width = 252, VerticalAlignment = VerticalAlignment.Top };
            totals.SetResourceReference(StyleProperty, "MetricCard");
            SetDock(totals, Dock.Right);
            frame.Children.Add(totals);
            SizeChanged += (_, _) => totals.Visibility = ActualWidth >= 830 ? Visibility.Visible : Visibility.Collapsed;
        }
        frame.Children.Add(_body);
        card.Child = frame;
        var border = new ScrollViewer
        {
            Content = card, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        card.SetResourceReference(StyleProperty, "SurfaceCard");
        Children.Add(border);
        var close = Button(L.Get("Common.Cancel"), _owner.CloseEditor);
        _actions.Children.Add(close);
        switch (mode)
        {
            case "portfolios": ManagePortfolios(); break;
            case "assets": ManageAssets(); break;
            case "portfolio": PortfolioFields(); break;
            case "asset": AssetFields(); break;
            case "trade": TradeFields(); break;
            case "quote": QuoteFields(); break;
            default: throw InvestmentRules.Invalid();
        }
        if (restored is not null) Restore(restored);
        if (mode == "trade")
        {
            foreach (var field in _fields.Values.OfType<TextBox>())
                field.TextChanged += (_, _) => { if (!_restoring) UpdateTradeTotals(); };
            UpdateTradeFields();
        }
        Unloaded += (_, _) => { _cancellation.Cancel(); _cancellation.Dispose(); };
        Loaded += (_, _) => _fields.Values.FirstOrDefault(field => field.IsVisible)?.Focus();
    }

    private static string IdText(Guid? id) => id?.ToString("D") ?? "";
    private static string DateText(DateOnly date) => date.ToString(L.DatePattern, Format);
    private static string Number(decimal? number) => number?.ToString("0.############################", Format) ?? "";
    private static string EnumName<T>(T value) where T : struct, Enum => value.ToString();
    private static DateOnly CurrentDate => DateOnly.FromDateTime(DateTime.Today);

    private void ManagePortfolios()
    {
        Select("pick", K("Portfolio"), Book.Portfolios.OrderBy(item => item.Name).Select(item => new Choice(IdText(item.Id), item.Name)), IdText(TargetId));
        _actions.Children.Add(Button(K("Add"), () => _owner.OpenEditor("portfolio", null)));
        _actions.Children.Add(Button(K("Edit"), () => { if (Id("pick") is { } id) _owner.OpenEditor("portfolio", id); }));
        _actions.Children.Add(Button(K("Delete"), () =>
        {
            if (Id("pick") is { } id) _owner.DeleteFromEditor(Book with { Portfolios = Book.Portfolios.Where(item => item.Id != id).ToArray() });
        }));
    }

    private void ManageAssets()
    {
        Select("pick", K("Asset"), _owner.AssetChoices(), IdText(TargetId));
        _actions.Children.Add(Button(K("Add"), () => _owner.OpenEditor("asset", null)));
        _actions.Children.Add(Button(K("Edit"), () => { if (Id("pick") is { } id) _owner.OpenEditor("asset", id); }));
        _actions.Children.Add(Button(K("Delete"), () =>
        {
            if (Id("pick") is { } id) _owner.DeleteFromEditor(Book with { Assets = Book.Assets.Where(item => item.Id != id).ToArray() });
        }));
    }

    private void PortfolioFields()
    {
        var old = Book.Portfolios.SingleOrDefault(item => item.Id == TargetId);
        var used = old is not null && Book.Trades.Any(t => t.PortfolioId == old.Id || t.TargetPortfolioId == old.Id);
        Text("name", L.Get("Common.NameAccessKey"), old?.Name, 120);
        ChooseCurrency("currency", K("Currency"), old?.CurrencyCode);
        Options("method", K("CostMethod"), "Method.", old?.CostMethod ?? InvestmentCostMethod.Fifo);
        if (used)
        {
            _fields["currency"].IsEnabled = false;
            _fields["method"].IsEnabled = false;
        }
        Flag("wealth", K("Include"), old?.IncludeInNetWorth ?? false);
        Select("account", K("CashAccount"), Accounts(old?.CashAccountId), IdText(old?.CashAccountId), true);
        ApplyButton(() =>
        {
            var revised = new InvestmentPortfolio(_id, Required("name"), Required("currency"), EnumValue<InvestmentCostMethod>("method"),
                Checked("wealth"), Id("account"));
            _owner.Apply(Book with { Portfolios = Replace(Book.Portfolios, revised, item => item.Id) }, _id);
        });
    }

    private void AssetFields()
    {
        var old = Book.Assets.SingleOrDefault(item => item.Id == TargetId);
        Text("name", L.Get("Common.NameAccessKey"), old?.Name, 120);
        Text("symbol", K("Symbol"), old?.Symbol, 32);
        Options("kind", L.Get("Common.Type"), "AssetKind.", old?.Kind ?? InvestmentAssetKind.Stock);
        ChooseCurrency("currency", K("Currency"), old?.CurrencyCode);
        Text("decimals", K("Precision"), (old?.QuantityDecimals ?? 4).ToString(Format), 2);
        Text("isin", "ISIN", old?.Isin, 12);
        Text("exchange", K("Exchange"), old?.Exchange, 40);
        Text("source", K("Source"), old?.QuoteSource, 120);
        Text("notes", K("Notes"), old?.Notes, 4000, true);
        if (old is not null)
        {
            var key = Text("assetId", K("AssetId"), IdText(old.Id), 36);
            key.IsReadOnly = true;
        }
        ApplyButton(() =>
        {
            var revised = new InvestmentAsset(_id, Required("name"), Value("symbol") ?? "", EnumValue<InvestmentAssetKind>("kind"),
                Required("currency"), Integer("decimals"), Value("isin")?.ToUpperInvariant(), Value("exchange"), Value("source"), Value("notes"));
            _owner.Apply(Book with { Assets = Replace(Book.Assets, revised, item => item.Id) });
        });
    }

    private void QuoteFields()
    {
        var old = Book.Quotes.SingleOrDefault(item => item.Id == TargetId);
        var selected = old?.AssetId ?? _quoteAsset ?? Book.Assets.FirstOrDefault()?.Id;
        var instrument = Select("asset", K("Asset"), _owner.AssetChoices(), IdText(selected));
        if (old is not null) instrument.IsEnabled = false;
        Text("date", L.Get("Common.Date"), DateText(old?.Date ?? CurrentDate), 24);
        Text("price", K("Price"), Number(old?.Price), 35);
        Text("source", K("Source"), old?.Source ?? Book.Assets.SingleOrDefault(item => item.Id == selected)?.QuoteSource, 120);
        Text("observed", K("ObservedAt") + " (HH:mm ±HH:mm)", old?.ObservedAt?.ToString("HH:mm zzz", CultureInfo.InvariantCulture), 12);
        ApplyButton(() =>
        {
            var date = ReadDate();
            DateTimeOffset? observation = null;
            if (Value("observed") is { } time)
            {
                if (!DateTimeOffset.TryParseExact(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " " + time,
                    "yyyy-MM-dd HH:mm zzz", CultureInfo.InvariantCulture, DateTimeStyles.None, out var timestamp) || timestamp > DateTimeOffset.Now)
                    throw InvestmentRules.Invalid("Investments.QuoteInvalid");
                observation = timestamp;
            }
            var revised = new InvestmentQuote(_id, Id("asset") ?? throw InvestmentRules.Invalid(), date, Decimal("price"),
                Required("source"), observation, DateTimeOffset.UtcNow);
            _owner.Apply(Book with { Quotes = Replace(Book.Quotes, revised, item => item.Id) });
        });
    }

    private void TradeFields()
    {
        var old = Book.Trades.SingleOrDefault(item => item.Id == TargetId);
        var source = old?.PortfolioId ?? _portfolioId;
        var portfolio = Book.Portfolios.Single(item => item.Id == source);
        Select("owner", K("Portfolio"), Book.Portfolios.Select(item => new Choice(IdText(item.Id), item.Name)), IdText(source)).IsEnabled = false;
        Options("kind", L.Get("Common.Type"), "Kind.", old?.Kind ?? InvestmentKind.Buy);
        Text("date", L.Get("Common.Date"), DateText(old?.Date ?? CurrentDate), 24);
        Select("asset", K("Asset"), _owner.AssetChoices(), IdText(old?.AssetId ?? _tradeAsset), true);
        Text("quantity", K("Quantity"), Number(old?.Quantity), 35);
        Text("price", K("Price"), Number(old?.UnitPrice), 35);
        ChooseCurrency("currency", K("Settlement"), old?.SettlementCode ??
            _model.Accounts.FirstOrDefault(account => account.Account.Id == portfolio.CashAccountId)?.CurrencyCode ?? portfolio.CurrencyCode);
        Text("gross", K("Gross"), Number(old?.Gross), 35);
        Text("fee", K("Fees"), Number(old?.Fee), 35);
        Text("settlementRate", K("SettlementRate"), Number(old?.SettlementPerQuote), 35);
        Text("referenceRate", K("ReferenceRate") + " (" + portfolio.CurrencyCode + ")", Number(old?.ReferencePerSettlement), 35);
        Text("rateSource", K("RateSource"), old?.RateSource, 120);
        Select("target", K("Target"), Book.Portfolios.Where(item => item.Id != source && item.CurrencyCode == portfolio.CurrencyCode)
            .Select(item => new Choice(IdText(item.Id), item.Name)), IdText(old?.TargetPortfolioId), true);
        Text("numerator", K("SplitNumerator"), old?.SplitNumerator.ToString(Format), 10);
        Text("denominator", K("SplitDenominator"), old?.SplitDenominator.ToString(Format), 10);
        Flag("splitCash", K("SplitCashInLieu"), old?.Kind == InvestmentKind.Split && old.Gross > 0);
        var already = old?.LedgerId is { } ledger ? new[] { CashChoice(ledger) } : [];
        _cash = Select("ledger", K("BankEntry"), already, IdText(old?.LedgerId), true);
        Select("newAccount", K("CreateBank"), Accounts(), "", true);
        Text("notes", K("Notes"), old?.Notes, 4000, true);
        foreach (var key in new[] { "kind", "asset", "currency", "ledger" })
            ((ComboBox)_fields[key]).SelectionChanged += (_, _) => { if (!_restoring) UpdateTradeFields(); };
        ((CheckBox)_fields["splitCash"]).Checked += (_, _) => { if (!_restoring) UpdateTradeFields(); };
        ((CheckBox)_fields["splitCash"]).Unchecked += (_, _) => { if (!_restoring) UpdateTradeFields(); };
        _findCash = Button(K("MatchBank"), () =>
        {
            var trade = ReadTrade(old);
            var matches = _owner.CashMatches(trade, portfolio);
            var current = IdText(trade.LedgerId);
            SetChoices(_cash, matches, current, true);
            _message.Text = L.Format("Investments.MatchCount", matches.Count);
        });
        _actions.Children.Add(_findCash);
        var fx = Button(K("CachedFx"), () => { });
        _findFx = fx;
        fx.Click += async (_, _) =>
        {
            var token = _cancellation.Token;
            try
            {
                var date = ReadDate();
                var settlement = _model.ResolveCurrency(Required("currency"));
                var kind = EnumValue<InvestmentKind>("kind");
                var instrument = Book.Assets.SingleOrDefault(item => item.Id == Id("asset"));
                var reference = _model.ResolveCurrency(portfolio.CurrencyCode);
                fx.IsEnabled = false;
                var engine = new InvestmentValuation(App.HistoricalFx);
                var a = (InvestmentRules.IsCapitalTrade(kind) || kind == InvestmentKind.Opening) && instrument is not null
                    ? await engine.FindRateAsync(date, instrument.CurrencyCode, settlement, App.SelectedRateProvider, token) : (1m, "");
                var b = await engine.FindRateAsync(date, settlement.Code, reference, App.SelectedRateProvider, token);
                token.ThrowIfCancellationRequested();
                if (a is null || b is null) throw InvestmentRules.Invalid("Investments.MissingFx");
                if (kind != EnumValue<InvestmentKind>("kind") || instrument?.Id != Id("asset") ||
                    settlement.Code != Value("currency") || date != ReadDate()) return;
                SetText("settlementRate", Number(a.Value.Item1));
                SetText("referenceRate", Number(b.Value.Rate));
                SetText("rateSource", string.Join(" / ", new[] { a.Value.Item2, b.Value.Source }.Where(text => text.Length != 0).Distinct()));
                _message.Text = "";
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or OverflowException)
            { if (!token.IsCancellationRequested) _message.Text = ex.Message; }
            finally { if (!token.IsCancellationRequested) fx.IsEnabled = true; }
        };
        _actions.Children.Add(fx);
        ApplyButton(() =>
        {
            var revised = ReadTrade(old);
            _owner.Apply(Book with { Trades = Replace(Book.Trades, revised, item => item.Id) },
                account: Visible("newAccount") ? Id("newAccount") : null, trade: revised.Id);
        });
    }

    private Choice CashChoice(Guid ledger)
    {
        var row = _model.InvestmentLedgerRow(ledger);
        return new Choice(IdText(ledger), row is null ? K("Linked") : row.Label);
    }

    private InvestmentTrade ReadTrade(InvestmentTrade? old)
    {
        var portfolio = Book.Portfolios.Single(item => item.Id == Id("owner"));
        var kind = EnumValue<InvestmentKind>("kind");
        var assetId = Visible("asset") ? Id("asset") : null;
        var asset = Book.Assets.SingleOrDefault(item => item.Id == assetId);
        var priced = InvestmentRules.IsCapitalTrade(kind) || kind == InvestmentKind.Opening;
        var settlement = Visible("currency") ? _model.ResolveCurrency(Required("currency")) : null;
        var quantity = Visible("quantity") ? Decimal("quantity") : 0;
        var price = priced ? Decimal("price") : 0;
        decimal? rate = priced ? settlement!.Code == asset?.CurrencyCode ? 1m : Decimal("settlementRate") : null;
        var gross = priced ? InvestmentRules.TradeGross(quantity, price, rate!.Value, settlement!) : Visible("gross") ? Decimal("gross") : 0;
        var fee = Visible("fee") ? Decimal("fee", blank: 0) : 0;
        return new(_id, old?.Sequence ?? checked(Book.Trades.Select(item => item.Sequence).DefaultIfEmpty().Max() + 1),
            portfolio.Id, ReadDate(), kind, assetId, quantity, price, gross, fee, settlement?.Code, rate,
            settlement is null ? null : settlement.Code == portfolio.CurrencyCode ? 1 : Decimal("referenceRate"),
            Visible("ledger") ? Id("ledger") : null, Visible("target") ? Id("target") : null,
            Visible("numerator") ? Integer("numerator") : 0, Visible("denominator") ? Integer("denominator") : 0,
            Value("notes"), Visible("rateSource") ? Value("rateSource") : null);
    }

    private void UpdateTradeFields()
    {
        var kind = EnumValue<InvestmentKind>("kind");
        var portfolio = Book.Portfolios.Single(item => item.Id == Id("owner"));
        var asset = Book.Assets.SingleOrDefault(item => item.Id == Id("asset"));
        var priced = InvestmentRules.IsCapitalTrade(kind) || kind == InvestmentKind.Opening;
        var splitCash = kind == InvestmentKind.Split && Checked("splitCash");
        var monetary = priced || splitCash || kind is InvestmentKind.Dividend or InvestmentKind.Coupon or InvestmentKind.Income or InvestmentKind.Fee
            or InvestmentKind.Deposit or InvestmentKind.Withdrawal;
        var cashTransfer = kind is InvestmentKind.Deposit or InvestmentKind.Withdrawal;
        var ledger = monetary && kind != InvestmentKind.Opening;
        var settlement = Value("currency");
        var settlementFx = priced && asset is not null && asset.CurrencyCode != settlement;
        var referenceFx = monetary && settlement != portfolio.CurrencyCode;
        Show("asset", !cashTransfer);
        Show("quantity", priced || kind == InvestmentKind.Transfer);
        Show("price", priced);
        Show("gross", monetary && !priced && kind != InvestmentKind.Fee);
        Show("fee", ledger && !cashTransfer);
        Show("currency", monetary);
        Show("settlementRate", settlementFx);
        Show("referenceRate", referenceFx);
        Show("rateSource", settlementFx || referenceFx);
        Show("target", kind == InvestmentKind.Transfer);
        Show("numerator", kind == InvestmentKind.Split);
        Show("denominator", kind == InvestmentKind.Split);
        Show("splitCash", kind == InvestmentKind.Split);
        Show("ledger", ledger);
        Show("newAccount", ledger && !cashTransfer && TargetId is null && Id("ledger") is null);
        if (_findCash is not null) _findCash.Visibility = ledger ? Visibility.Visible : Visibility.Collapsed;
        if (_findFx is not null) _findFx.Visibility = settlementFx || referenceFx ? Visibility.Visible : Visibility.Collapsed;
        UpdateTradeTotals();
    }

    private void UpdateTradeTotals()
    {
        _tradeTotals.Text = "";
        try
        {
            var old = Book.Trades.SingleOrDefault(item => item.Id == TargetId);
            var trade = ReadTrade(old);
            if (trade.SettlementCode is not { } code) return;
            var currency = _model.ResolveCurrency(code);
            string Amount(decimal? value) => value is { } amount
                ? amount.ToString("N" + currency.DecimalPlaces, Format) + " " + code : "—";
            _tradeTotals.Text = string.Join(Environment.NewLine + Environment.NewLine,
                K("Gross") + Environment.NewLine + Amount(trade.Gross),
                K("Fees") + Environment.NewLine + Amount(trade.Fee),
                K("Net") + Environment.NewLine + Amount(trade.Cash));
        }
        catch (Exception ex) when (ex is ArgumentException or OverflowException or InvalidOperationException) { }
    }

    private IEnumerable<Choice> Accounts(Guid? preserve = null) => _model.Accounts.Where(item => !item.Account.IsArchived || item.Account.Id == preserve)
        .Select(item => new Choice(IdText(item.Account.Id), item.Account.Name + " · " + item.CurrencyCode));

    private void ChooseCurrency(string key, string label, string? selected)
    {
        var currency = selected is null ? null : _model.ResolveCurrency(selected);
        var choices = _model.CurrencyChoicesForNewUse(currency).Concat(currency is null ? [] : [currency]).DistinctBy(item => item.Code)
            .OrderBy(item => item.Code).Select(item => new Choice(item.Code, item.Code + " · " + item.Name)).ToArray();
        Select(key, label, choices, selected ?? choices.FirstOrDefault(item => item.Value == "EUR")?.Value ?? choices.FirstOrDefault()?.Value);
    }

    private void Options<T>(string key, string label, string prefix, T value) where T : struct, Enum =>
        Select(key, label, Enum.GetValues<T>().Select(item => new Choice(EnumName(item), K(prefix + EnumName(item)))), EnumName(value));

    private ComboBox Select(string key, string label, IEnumerable<Choice> choices, string? selected, bool blank = false)
    {
        var combo = new ComboBox { DisplayMemberPath = nameof(Choice.Label), SelectedValuePath = nameof(Choice.Value) };
        SetChoices(combo, choices, selected, blank);
        Field(key, label, combo);
        return combo;
    }

    private static void SetChoices(ComboBox combo, IEnumerable<Choice> choices, string? selected, bool blank)
    {
        combo.ItemsSource = (blank ? new[] { new Choice("", "—") }.Concat(choices) : choices).ToArray();
        combo.SelectedValue = selected ?? "";
        if (combo.SelectedIndex < 0 && combo.Items.Count != 0) combo.SelectedIndex = 0;
    }

    private TextBox Text(string key, string label, string? value, int max, bool multiline = false)
    {
        var text = new TextBox { Text = value ?? "", MaxLength = max, AcceptsReturn = multiline, MinHeight = multiline ? 62 : 29,
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap };
        Field(key, label, text);
        return text;
    }

    private void Flag(string key, string label, bool value) => Field(key, label, new CheckBox { IsChecked = value });

    private void Field(string key, string label, Control control)
    {
        AutomationProperties.SetName(control, label.Replace("_", "", StringComparison.Ordinal));
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 5), MinWidth = 525 };
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(205) });
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(new Label { Content = new AccessText { Text = label, TextWrapping = TextWrapping.Wrap }, Target = control });
        if (key == "date" && control is TextBox date)
        {
            var input = new DockPanel();
            var calendar = new TransactionCalendar { DateInput = date, Margin = new Thickness(4, 0, 0, 0) };
            SetDock(calendar, Dock.Right);
            input.Children.Add(calendar);
            input.Children.Add(date);
            Grid.SetColumn(input, 1);
            grid.Children.Add(input);
        }
        else
        {
            Grid.SetColumn(control, 1);
            grid.Children.Add(control);
        }
        _body.Children.Add(grid);
        _fields.Add(key, control);
        _rows.Add(key, grid);
    }

    private Button Button(string label, Action action)
    {
        var button = new Button { Content = label, Margin = new Thickness(6, 6, 0, 0), MinHeight = 29 };
        button.Click += (_, _) =>
        {
            try { action(); }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or OverflowException or DocumentException)
            { _message.Text = ex.Message; }
        };
        return button;
    }

    private void ApplyButton(Action action)
    {
        var button = Button(L.Get("Common.Apply"), action);
        button.SetResourceReference(StyleProperty, "PrimaryButton");
        button.IsDefault = true;
        _actions.Children.Add(button);
    }

    private void Show(string key, bool visible) => _rows[key].Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    private bool Visible(string key) => _rows[key].Visibility == Visibility.Visible;
    private void SetText(string key, string? text) => ((TextBox)_fields[key]).Text = text ?? "";

    private string? Value(string key)
    {
        var text = _fields[key] switch { TextBox field => field.Text.Trim(), ComboBox choice => choice.SelectedValue as string, _ => null };
        return string.IsNullOrEmpty(text) ? null : text;
    }

    private string Required(string key) => Value(key) ?? throw InvestmentRules.Invalid();
    private Guid? Id(string key) => Guid.TryParse(Value(key), out var id) ? id : null;
    private bool Checked(string key) => ((CheckBox)_fields[key]).IsChecked == true;
    private T EnumValue<T>(string key) where T : struct, Enum =>
        Enum.TryParse<T>(Value(key), out var value) ? value : throw InvestmentRules.Invalid();
    private int Integer(string key) => int.TryParse(Value(key), NumberStyles.None, Format, out var value) ? value : throw InvestmentRules.Invalid();
    private decimal Decimal(string key, decimal? blank = null)
    {
        var text = Value(key);
        if (text is null && blank.HasValue) return blank.Value;
        return decimal.TryParse(text, NumberStyles.AllowDecimalPoint, Format, out var amount) ? amount : throw InvestmentRules.Invalid();
    }
    private DateOnly ReadDate() => L.TryReadDate(Value("date"), out var date) && date <= CurrentDate ? date : throw InvestmentRules.Invalid();
    private T[] Replace<T>(IReadOnlyList<T> list, T item, Func<T, Guid> id) =>
        list.Any(value => id(value) == _id) ? list.Select(value => id(value) == _id ? item : value).ToArray() : [.. list, item];

    internal Dictionary<string, string?> Capture()
    {
        var result = _fields.ToDictionary(pair => pair.Key, pair => pair.Value switch
        {
            TextBox text => text.Text,
            ComboBox choices => choices.SelectedValue as string,
            CheckBox flag => flag.IsChecked == true ? "1" : "0",
            _ => null
        });
        result["editorId"] = IdText(_id);
        return result;
    }

    private void Restore(Dictionary<string, string?> state)
    {
        _restoring = true;
        try
        {
            foreach (var (key, field) in _fields)
            {
                if (!state.TryGetValue(key, out var value)) continue;
                switch (field)
                {
                    case TextBox text: text.Text = value ?? ""; break;
                    case ComboBox combo:
                        if (key == "ledger" && Guid.TryParse(value, out var ledger) &&
                            !combo.Items.Cast<Choice>().Any(item => item.Value == value))
                            SetChoices(combo, [CashChoice(ledger)], value, true);
                        else combo.SelectedValue = value;
                        break;
                    case CheckBox flag: flag.IsChecked = value == "1"; break;
                }
            }
        }
        finally { _restoring = false; }
    }
}
