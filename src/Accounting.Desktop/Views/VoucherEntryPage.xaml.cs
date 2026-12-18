using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Accounting.Core.Abstractions;
using Accounting.Core.Domain;
using Accounting.Core.Engine;

namespace Accounting.Desktop.Views;

/// <summary>
/// Voucher entry, including the bill-wise settlement that section 10 calls one of
/// the most important features of the application.
///
/// The screen changes shape with the voucher type rather than showing every field
/// greyed out: an operator entering a receipt should see a receipt, not a form
/// with six irrelevant boxes on it.
/// </summary>
public partial class VoucherEntryPage : UserControl, IRefreshablePage
{
    private VoucherType _type = VoucherType.Receipt;
    private string? _editingVoucherId;
    private readonly ObservableCollection<BillRow> _bills = new();
    private readonly ObservableCollection<JournalRow> _journalRows = new();
    private bool _loading;

    public VoucherEntryPage()
    {
        InitializeComponent();
        BillGrid.ItemsSource = _bills;
        JournalGrid.ItemsSource = _journalRows;

        Loaded += (_, _) => Refresh();
        PreviewKeyDown += OnKeyDown;
    }

    private AppSession Session => AppSession.Current;

    public void Refresh()
    {
        if (!AppSession.IsOpen) return;
        _loading = true;

        var companies = Session.Store.GetCompanies().ToList();
        CompanyBox.ItemsSource = companies;
        CompanyBox.SelectedValue = Session.ActiveCompanyId ?? companies.FirstOrDefault()?.Id;
        if (CompanyBox.SelectedItem is null && companies.Count > 0) CompanyBox.SelectedIndex = 0;

        DateBox.SelectedDate ??= Session.Today.ToDateTime(TimeOnly.MinValue);

        if (TypeReceipt.IsChecked != true && _editingVoucherId is null)
            TypeReceipt.IsChecked = true;

        _loading = false;
        ApplyType();
    }

    /// <summary>Opens the screen on a given voucher type, or loads one for editing.</summary>
    public void Prepare(VoucherType type, string? voucherId = null)
    {
        _type = type;
        _editingVoucherId = voucherId;

        SetTypeRadio(type);

        if (voucherId is not null) LoadForEdit(voucherId);
        else ApplyType();
    }

    /// <summary>
    /// The radio buttons are named in XAML rather than found by walking the visual
    /// tree: Prepare can be called before the page has been rendered, and a tree
    /// walk would silently find nothing at that point.
    /// </summary>
    private void SetTypeRadio(VoucherType type)
    {
        _loading = true;
        TypeReceipt.IsChecked = type == VoucherType.Receipt;
        TypePayment.IsChecked = type == VoucherType.Payment;
        TypeSales.IsChecked = type == VoucherType.Sales;
        TypePurchase.IsChecked = type == VoucherType.Purchase;
        TypeContra.IsChecked = type == VoucherType.Contra;
        TypeJournal.IsChecked = type == VoucherType.Journal;
        _loading = false;
    }

    private void OnTypeChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (sender is not RadioButton { Tag: string tag }) return;
        if (!Enum.TryParse<VoucherType>(tag, out var type)) return;

        _type = type;
        _editingVoucherId = null;
        ApplyType();
    }

    // =====================================================================
    // Shaping the form to the voucher type
    // =====================================================================
    private void ApplyType()
    {
        if (!AppSession.IsOpen || CompanyBox.SelectedValue is not string companyId) return;

        HideError();
        var ledgers = Session.Store.GetLedgers(companyId).ToList();
        var cashBank = ledgers.Where(l => l.IsCashOrBank).ToList();

        AllocationCard.Visibility = Visibility.Collapsed;
        JournalCard.Visibility = Visibility.Collapsed;
        SecondAccountGroup.Visibility = Visibility.Collapsed;
        LedgerGroupPanel.Visibility = Visibility.Collapsed;
        PartyGroup.Visibility = Visibility.Visible;
        AccountGroup.Visibility = Visibility.Visible;
        DiscountGroup.Visibility = Visibility.Visible;
        CancelVoucherButton.Visibility = _editingVoucherId is null
            ? Visibility.Collapsed : Visibility.Visible;

        switch (_type)
        {
            case VoucherType.Receipt:
                TitleText.Text = "Money Received";
                SubtitleText.Text = "Record money coming in from a customer and clear their bills.";
                PartyLabel.Text = "RECEIVED FROM (CUSTOMER)";
                AccountLabel.Text = "RECEIVED INTO (CASH / BANK)";
                AmountLabel.Text = "AMOUNT RECEIVED";
                DiscountLabel.Text = "DISCOUNT ALLOWED";
                LoadParties(companyId, LedgerGroup.SundryDebtors);
                AccountBox.ItemsSource = cashBank;
                AllocationCard.Visibility = Visibility.Visible;
                AllocationTitle.Text = "Settle Against Outstanding Sales Bills";
                break;

            case VoucherType.Payment:
                TitleText.Text = "Payment";
                SubtitleText.Text = "Record money going out, to a supplier or against an expense head.";
                PartyLabel.Text = "PAID TO (SUPPLIER) — leave blank for a direct expense";
                AccountLabel.Text = "PAID FROM (CASH / BANK)";
                AmountLabel.Text = "AMOUNT PAID";
                DiscountLabel.Text = "DISCOUNT RECEIVED";
                LoadParties(companyId, LedgerGroup.SundryCreditors);
                AccountBox.ItemsSource = cashBank;
                LedgerGroupPanel.Visibility = Visibility.Visible;
                LedgerLabel.Text = "OR EXPENSE HEAD";
                LedgerBox.ItemsSource = ledgers
                    .Where(l => l.Group is LedgerGroup.GeneralExpenses or LedgerGroup.Purchase
                                        or LedgerGroup.FixedAssets or LedgerGroup.Capital)
                    .ToList();
                AllocationCard.Visibility = Visibility.Visible;
                AllocationTitle.Text = "Settle Against Outstanding Purchase Bills";
                break;

            case VoucherType.Sales:
                TitleText.Text = "Sales Invoice";
                SubtitleText.Text = "Raise a sales bill. A credit sale creates an outstanding bill for the party.";
                PartyLabel.Text = "CUSTOMER";
                AccountLabel.Text = "CASH SALE INTO (leave blank for a credit sale)";
                AmountLabel.Text = "GROSS INVOICE AMOUNT";
                DiscountLabel.Text = "INVOICE DISCOUNT";
                LoadParties(companyId, LedgerGroup.SundryDebtors);
                AccountBox.ItemsSource = PrependBlank(cashBank);
                break;

            case VoucherType.Purchase:
                TitleText.Text = "Purchase Invoice";
                SubtitleText.Text = "Record a purchase. A credit purchase creates an amount payable to the supplier.";
                PartyLabel.Text = "SUPPLIER";
                AccountLabel.Text = "CASH PURCHASE FROM (leave blank for credit)";
                AmountLabel.Text = "GROSS PURCHASE AMOUNT";
                DiscountLabel.Text = "DISCOUNT RECEIVED";
                LoadParties(companyId, LedgerGroup.SundryCreditors);
                AccountBox.ItemsSource = PrependBlank(cashBank);
                break;

            case VoucherType.Contra:
                TitleText.Text = "Cash / Bank Transfer";
                SubtitleText.Text = "Move money between your own accounts. This creates no income and no expense.";
                PartyGroup.Visibility = Visibility.Collapsed;
                DiscountGroup.Visibility = Visibility.Collapsed;
                AccountLabel.Text = "TRANSFER FROM";
                SecondAccountLabel.Text = "TRANSFER TO";
                SecondAccountGroup.Visibility = Visibility.Visible;
                AmountLabel.Text = "AMOUNT";
                AccountBox.ItemsSource = cashBank;
                SecondAccountBox.ItemsSource = cashBank;
                break;

            case VoucherType.Journal:
                TitleText.Text = "Journal";
                SubtitleText.Text = "An adjustment between ledgers. Debits must equal credits.";
                PartyGroup.Visibility = Visibility.Collapsed;
                AccountGroup.Visibility = Visibility.Collapsed;
                DiscountGroup.Visibility = Visibility.Collapsed;
                JournalCard.Visibility = Visibility.Visible;
                JournalLedgerColumn.ItemsSource = ledgers.Where(l => !l.IsCashOrBank).ToList();
                if (_journalRows.Count == 0)
                {
                    _journalRows.Add(new JournalRow());
                    _journalRows.Add(new JournalRow());
                }
                break;
        }

        if (_editingVoucherId is null)
            VoucherNoBox.Text = Session.Store.NextVoucherNumber(companyId, _type);

        UpdateAllocationSummary();
        UpdateJournalTotals();
    }

    private static List<Ledger> PrependBlank(List<Ledger> ledgers)
    {
        var list = new List<Ledger> { new() { Id = "", Name = "— Credit (no cash) —" } };
        list.AddRange(ledgers);
        return list;
    }

    private void LoadParties(string companyId, LedgerGroup group)
    {
        var choices = new List<PartyChoice>();
        foreach (var link in Session.Store.GetPartyLinks(companyId))
        {
            var ledger = Session.Store.GetLedger(link.LedgerId);
            if (ledger is null || ledger.Group != group) continue;
            var party = Session.Store.GetParty(link.PartyId);
            if (party is null || party.Status != RecordStatus.Active) continue;
            choices.Add(new PartyChoice(party.Id, link.LedgerId, party.Name));
        }

        PartyBox.ItemsSource = choices.OrderBy(c => c.Name).ToList();
        PartyBox.SelectedIndex = -1;
        PartyBalanceText.Text = "";
        _bills.Clear();
    }

    // =====================================================================
    // Bill allocation
    // =====================================================================
    private void OnPartySelected(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        LoadBillsForParty();
    }

    private void LoadBillsForParty()
    {
        _bills.Clear();
        if (CompanyBox.SelectedValue is not string companyId) return;
        if (PartyBox.SelectedItem is not PartyChoice choice) return;

        var ledger = Session.Store.GetLedger(choice.LedgerId);
        if (ledger is not null)
        {
            var balance = Session.Store.GetLedgerBalance(ledger.Id);
            PartyBalanceText.Text = balance == 0m
                ? "No balance outstanding."
                : $"Current balance: {Money.FormatDrCr(balance)}" +
                  (balance < 0m ? "  (advance held)" : "");
        }

        if (_type is not (VoucherType.Receipt or VoucherType.Payment)) return;

        var kind = _type == VoucherType.Receipt ? BillKind.Receivable : BillKind.Payable;
        var asOn = DateOnly.FromDateTime(DateBox.SelectedDate ?? DateTime.Today);

        foreach (var bill in Session.Engine.GetPartyBills(
                     companyId, choice.PartyId, kind, asOn,
                     onlyPending: true, excludeVoucherId: _editingVoucherId))
        {
            _bills.Add(new BillRow(bill));
        }

        UpdateAllocationSummary();
    }

    private void OnAutoAllocate(object sender, RoutedEventArgs e)
    {
        // Oldest bill first, which is what an accounts office does by default and
        // what the client's existing practice expects.
        var remaining = ParseAmount(AmountBox.Text);
        var remainingDiscount = ParseAmount(DiscountBox.Text);

        foreach (var row in _bills.OrderBy(b => b.BillDate))
        {
            if (remaining <= 0m && remainingDiscount <= 0m)
            {
                row.Selected = false;
                row.ApplyAmount = "";
                row.ApplyDiscount = "";
                continue;
            }

            var outstanding = row.Outstanding;
            var discount = Math.Min(remainingDiscount, outstanding);
            var amount = Math.Min(remaining, outstanding - discount);

            if (amount <= 0m && discount <= 0m)
            {
                row.Selected = false;
                row.ApplyAmount = "";
                row.ApplyDiscount = "";
                continue;
            }

            row.Selected = true;
            row.ApplyAmount = amount > 0m ? amount.ToString("0.00", CultureInfo.InvariantCulture) : "";
            row.ApplyDiscount = discount > 0m ? discount.ToString("0.00", CultureInfo.InvariantCulture) : "";

            remaining -= amount;
            remainingDiscount -= discount;
        }

        BillGrid.Items.Refresh();
        UpdateAllocationSummary();
    }

    private void OnClearAllocation(object sender, RoutedEventArgs e)
    {
        foreach (var row in _bills)
        {
            row.Selected = false;
            row.ApplyAmount = "";
            row.ApplyDiscount = "";
        }
        BillGrid.Items.Refresh();
        UpdateAllocationSummary();
    }

    private void OnAllocationEdited(object sender, DataGridCellEditEndingEventArgs e)
    {
        // The edit has not been committed to the bound object yet, so defer.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            foreach (var row in _bills)
                if (ParseAmount(row.ApplyAmount) > 0m || ParseAmount(row.ApplyDiscount) > 0m)
                    row.Selected = true;

            BillGrid.Items.Refresh();
            UpdateAllocationSummary();
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    private void OnAmountChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        UpdateAllocationSummary();

        var amount = ParseAmount(AmountBox.Text);
        AmountWordsText.Text = amount > 0m ? Money.ToWords(amount) : "";
    }

    private void UpdateAllocationSummary()
    {
        var amount = ParseAmount(AmountBox.Text);
        var allocated = _bills.Where(b => b.Selected).Sum(b => ParseAmount(b.ApplyAmount));
        var discount = _bills.Where(b => b.Selected).Sum(b => ParseAmount(b.ApplyDiscount));
        var unallocated = Money.Round(amount - allocated);

        SummaryAmountText.Text = Money.Format(amount);
        SummaryAllocatedText.Text = Money.Format(allocated);
        SummaryDiscountText.Text = Money.Format(discount);
        SummaryUnallocatedText.Text = Money.Format(unallocated);

        SummaryUnallocatedText.Foreground = unallocated switch
        {
            < 0m => (System.Windows.Media.Brush)FindResource("Negative"),
            > 0m => (System.Windows.Media.Brush)FindResource("Warning"),
            _ => (System.Windows.Media.Brush)FindResource("Positive")
        };

        BalanceHintText.Text = unallocated switch
        {
            < 0m => "More has been allocated than the voucher amount. Reduce the allocation.",
            > 0m when allocated > 0m =>
                $"{Money.Format(unallocated)} will be held as an advance against this party.",
            > 0m when _type is VoucherType.Receipt or VoucherType.Payment =>
                "Nothing allocated: the whole amount will be held as an advance.",
            _ => ""
        };
    }

    // =====================================================================
    // Journal
    // =====================================================================
    private void OnJournalEdited(object sender, DataGridCellEditEndingEventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(UpdateJournalTotals),
            System.Windows.Threading.DispatcherPriority.Background);
    }

    private void UpdateJournalTotals()
    {
        if (JournalCard.Visibility != Visibility.Visible) return;

        var debit = _journalRows.Sum(r => ParseAmount(r.Debit));
        var credit = _journalRows.Sum(r => ParseAmount(r.Credit));
        var difference = Money.Round(debit - credit);

        JournalTotalsText.Text =
            $"Debit {Money.Format(debit)}    Credit {Money.Format(credit)}    " +
            (difference == 0m ? "Balanced" : $"Difference {Money.Format(Math.Abs(difference))}");

        JournalTotalsText.Foreground = difference == 0m
            ? (System.Windows.Media.Brush)FindResource("Positive")
            : (System.Windows.Media.Brush)FindResource("Negative");
    }

    // =====================================================================
    // Save
    // =====================================================================
    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control)
        {
            OnSave(sender, e);
            e.Handled = true;
        }
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        HideError();

        try
        {
            Session.Gate.ThrowIfBlocked();

            if (CompanyBox.SelectedValue is not string companyId)
                throw new AccountingException("Select a company.");

            var date = DateOnly.FromDateTime(DateBox.SelectedDate
                ?? throw new AccountingException("Select a date."));

            if (Session.DayEnd.IsClosed(date))
                throw new AccountingException(
                    $"{date:dd-MM-yyyy} has been closed. Reopen the day from Day-End Closing " +
                    "before entering or correcting anything on it.");

            var voucherNo = VoucherNoBox.Text.Trim();
            var narration = NarrationBox.Text.Trim();
            var reference = ReferenceBox.Text.Trim();
            var amount = ParseAmount(AmountBox.Text);
            var discount = ParseAmount(DiscountBox.Text);

            var posted = _type switch
            {
                VoucherType.Receipt => BuildReceipt(companyId, date, voucherNo, amount, discount,
                                                    narration, reference),
                VoucherType.Payment => BuildPayment(companyId, date, voucherNo, amount, discount,
                                                    narration, reference),
                VoucherType.Sales => BuildSales(companyId, date, voucherNo, amount, discount,
                                                narration, reference),
                VoucherType.Purchase => BuildPurchase(companyId, date, voucherNo, amount, discount,
                                                      narration, reference),
                VoucherType.Contra => BuildContra(companyId, date, voucherNo, amount,
                                                  narration, reference),
                VoucherType.Journal => BuildJournal(companyId, date, voucherNo, narration, reference),
                _ => throw new AccountingException("Unknown voucher type.")
            };

            if (_editingVoucherId is not null)
                posted = new PostedVoucher
                {
                    Voucher = posted.Voucher,
                    RaisedBill = posted.RaisedBill,
                    Allocations = posted.Allocations,
                    IsEdit = true,
                    ReplacesVoucherId = _editingVoucherId
                };

            Session.Store.SaveVoucher(posted, Session.User.UserName);

            MessageBox.Show(
                $"{_type} {posted.Voucher.VoucherNo} saved for {Money.Format(posted.Voucher.TotalDebit)}.",
                "Saved", MessageBoxButton.OK, MessageBoxImage.Information);

            ClearForm();
        }
        catch (AccountingException ex)
        {
            ShowError(ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            ShowError(ex.Message);
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            ShowError(ex.SqliteErrorCode == 19
                ? "A voucher with this number already exists for this company. " +
                  "Change the voucher number and save again."
                : "The entry could not be saved: " + ex.Message);
        }
    }

    private PostedVoucher BuildReceipt(string companyId, DateOnly date, string voucherNo,
                                       decimal amount, decimal discount,
                                       string narration, string reference)
    {
        if (PartyBox.SelectedItem is not PartyChoice party)
            throw new AccountingException("Select the customer the money came from.");
        if (AccountBox.SelectedValue is not string account || account.Length == 0)
            throw new AccountingException("Select the cash or bank account the money went into.");

        return Session.Engine.BuildReceipt(
            companyId, date, voucherNo, party.LedgerId, account, amount, discount,
            FindDiscountLedger(companyId, LedgerGroup.DiscountAllowed),
            CollectAllocations(), narration, reference);
    }

    private PostedVoucher BuildPayment(string companyId, DateOnly date, string voucherNo,
                                       decimal amount, decimal discount,
                                       string narration, string reference)
    {
        if (AccountBox.SelectedValue is not string account || account.Length == 0)
            throw new AccountingException("Select the cash or bank account the money came from.");

        var partyLedger = (PartyBox.SelectedItem as PartyChoice)?.LedgerId;
        var expenseLedger = LedgerBox.SelectedValue as string;

        return Session.Engine.BuildPayment(
            companyId, date, voucherNo, account, amount,
            string.IsNullOrEmpty(partyLedger) ? null : partyLedger,
            string.IsNullOrEmpty(expenseLedger) ? null : expenseLedger,
            discount, FindDiscountLedger(companyId, LedgerGroup.DiscountReceived),
            CollectAllocations(), narration, reference);
    }

    private PostedVoucher BuildSales(string companyId, DateOnly date, string voucherNo,
                                     decimal gross, decimal discount,
                                     string narration, string reference)
    {
        if (PartyBox.SelectedItem is not PartyChoice party)
            throw new AccountingException("Select the customer.");

        var account = AccountBox.SelectedValue as string;
        var isCash = !string.IsNullOrEmpty(account);

        return Session.Engine.BuildSales(
            companyId, date, voucherNo,
            RequireLedger(companyId, LedgerGroup.Sales, ChartOfAccounts.SalesAccount),
            gross, isCash ? TradeMode.Cash : TradeMode.Credit,
            party.LedgerId, account, discount,
            FindDiscountLedger(companyId, LedgerGroup.DiscountAllowed),
            string.IsNullOrWhiteSpace(reference) ? voucherNo : reference,
            null, narration, reference);
    }

    private PostedVoucher BuildPurchase(string companyId, DateOnly date, string voucherNo,
                                        decimal gross, decimal discount,
                                        string narration, string reference)
    {
        if (PartyBox.SelectedItem is not PartyChoice party)
            throw new AccountingException("Select the supplier.");

        var account = AccountBox.SelectedValue as string;
        var isCash = !string.IsNullOrEmpty(account);

        return Session.Engine.BuildPurchase(
            companyId, date, voucherNo,
            RequireLedger(companyId, LedgerGroup.Purchase, ChartOfAccounts.PurchaseAccount),
            gross, isCash ? TradeMode.Cash : TradeMode.Credit,
            party.LedgerId, account, discount,
            FindDiscountLedger(companyId, LedgerGroup.DiscountReceived),
            string.IsNullOrWhiteSpace(reference) ? voucherNo : reference,
            null, narration, reference);
    }

    private PostedVoucher BuildContra(string companyId, DateOnly date, string voucherNo,
                                      decimal amount, string narration, string reference)
    {
        if (AccountBox.SelectedValue is not string from || from.Length == 0)
            throw new AccountingException("Select the account to transfer from.");
        if (SecondAccountBox.SelectedValue is not string to || to.Length == 0)
            throw new AccountingException("Select the account to transfer to.");

        return Session.Engine.BuildContra(companyId, date, voucherNo, from, to, amount,
                                          narration, reference);
    }

    private PostedVoucher BuildJournal(string companyId, DateOnly date, string voucherNo,
                                       string narration, string reference)
    {
        var lines = _journalRows
            .Where(r => !string.IsNullOrEmpty(r.LedgerId))
            .Select(r => (r.LedgerId!, ParseAmount(r.Debit), ParseAmount(r.Credit)))
            .ToList();

        if (lines.Count < 2)
            throw new AccountingException("A journal needs at least two lines.");

        return Session.Engine.BuildJournal(companyId, date, voucherNo, lines, narration, reference);
    }

    private List<AllocationRequest> CollectAllocations() =>
        _bills.Where(b => b.Selected)
              .Select(b => new AllocationRequest
              {
                  BillId = b.BillId,
                  Amount = ParseAmount(b.ApplyAmount),
                  Discount = ParseAmount(b.ApplyDiscount)
              })
              .Where(a => a.Amount > 0m || a.Discount > 0m)
              .ToList();

    private string RequireLedger(string companyId, LedgerGroup group, string name)
    {
        var ledger = Session.Store.GetLedgers(companyId)
            .FirstOrDefault(l => l.Group == group)
            ?? throw new AccountingException(
                $"This company has no {name} account. Create one in Masters first.");
        return ledger.Id;
    }

    private string? FindDiscountLedger(string companyId, LedgerGroup group) =>
        Session.Store.GetLedgers(companyId).FirstOrDefault(l => l.Group == group)?.Id;

    // =====================================================================
    // Edit and cancel
    // =====================================================================
    private void LoadForEdit(string voucherId)
    {
        var voucher = Session.Store.GetVoucher(voucherId);
        if (voucher is null) return;

        _loading = true;
        _type = voucher.Type;
        CompanyBox.SelectedValue = voucher.CompanyId;
        DateBox.SelectedDate = voucher.Date.ToDateTime(TimeOnly.MinValue);
        VoucherNoBox.Text = voucher.VoucherNo;
        NarrationBox.Text = voucher.Narration;
        ReferenceBox.Text = voucher.Reference;
        _loading = false;

        ApplyType();

        if (voucher.PartyId is not null && PartyBox.ItemsSource is List<PartyChoice> choices)
            PartyBox.SelectedItem = choices.FirstOrDefault(c => c.PartyId == voucher.PartyId);

        var cashPosting = voucher.Postings
            .FirstOrDefault(p => Session.Store.GetLedger(p.LedgerId)?.IsCashOrBank == true);
        if (cashPosting is not null) AccountBox.SelectedValue = cashPosting.LedgerId;

        AmountBox.Text = voucher.TotalDebit.ToString("0.00", CultureInfo.InvariantCulture);

        SubtitleText.Text =
            $"Editing {voucher.Type} {voucher.VoucherNo}. Saving will cancel the original and " +
            "post a replacement, leaving both in the audit trail.";
        CancelVoucherButton.Visibility = Visibility.Visible;
    }

    private void OnCancelVoucher(object sender, RoutedEventArgs e)
    {
        if (_editingVoucherId is null) return;

        var reason = PromptDialog.Ask(
            Window.GetWindow(this),
            "Cancel voucher",
            "Why is this voucher being cancelled? This is recorded in the audit trail.");

        if (string.IsNullOrWhiteSpace(reason)) return;

        try
        {
            Session.Gate.ThrowIfBlocked();
            Session.Store.CancelVoucher(_editingVoucherId, Session.User.UserName, reason);
            MessageBox.Show("The voucher has been cancelled. It stays in the records, marked cancelled.",
                            "Cancelled", MessageBoxButton.OK, MessageBoxImage.Information);
            ClearForm();
        }
        catch (InvalidOperationException ex)
        {
            ShowError(ex.Message);
        }
    }

    private void OnClear(object sender, RoutedEventArgs e) => ClearForm();

    private void ClearForm()
    {
        _editingVoucherId = null;
        AmountBox.Text = "";
        DiscountBox.Text = "";
        NarrationBox.Text = "";
        ReferenceBox.Text = "";
        AmountWordsText.Text = "";
        PartyBox.SelectedIndex = -1;
        LedgerBox.SelectedIndex = -1;
        _bills.Clear();
        _journalRows.Clear();
        HideError();
        ApplyType();
    }

    private void OnCompanySelected(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        ApplyType();
    }

    private void OnDateChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        LoadBillsForParty();
    }

    // =====================================================================
    // Helpers
    // =====================================================================
    private static decimal ParseAmount(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0m;
        var cleaned = text.Replace(",", "").Replace("\u20B9", "").Trim();
        return decimal.TryParse(cleaned, NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? Money.Round(value) : 0m;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorBanner.Visibility = Visibility.Visible;
        ErrorBanner.BringIntoView();
    }

    private void HideError() => ErrorBanner.Visibility = Visibility.Collapsed;

    private sealed record PartyChoice(string PartyId, string LedgerId, string Name);

    /// <summary>One outstanding bill, bound to the allocation grid.</summary>
    private sealed class BillRow : INotifyPropertyChanged
    {
        private bool _selected;
        private string _applyAmount = "";
        private string _applyDiscount = "";

        public BillRow(BillOutstanding bill)
        {
            BillId = bill.Bill.Id;
            BillNo = bill.Bill.BillNo;
            BillDate = bill.Bill.BillDate;
            BillAmount = bill.Bill.Amount;
            Settled = bill.Settled + bill.DiscountGiven;
            Outstanding = bill.Outstanding;
            DaysPending = bill.DaysPending;
            StatusText = bill.Status switch
            {
                BillStatus.PartiallyPaid => "Partly Paid",
                BillStatus.FullyPaid => "Fully Paid",
                _ => "Unpaid"
            };
        }

        public string BillId { get; }
        public string BillNo { get; }
        public DateOnly BillDate { get; }
        public decimal BillAmount { get; }
        public decimal Settled { get; }
        public decimal Outstanding { get; }
        public int DaysPending { get; }
        public string StatusText { get; }

        public string BillDateText => BillDate.ToString("dd-MM-yyyy");
        public string BillAmountText => Money.Format(BillAmount);
        public string SettledText => Settled > 0m ? Money.Format(Settled) : "-";
        public string OutstandingText => Money.Format(Outstanding);

        public bool Selected
        {
            get => _selected;
            set { _selected = value; Notify(nameof(Selected)); }
        }

        public string ApplyAmount
        {
            get => _applyAmount;
            set { _applyAmount = value; Notify(nameof(ApplyAmount)); }
        }

        public string ApplyDiscount
        {
            get => _applyDiscount;
            set { _applyDiscount = value; Notify(nameof(ApplyDiscount)); }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void Notify(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    private sealed class JournalRow
    {
        public string? LedgerId { get; set; }
        public string Debit { get; set; } = "";
        public string Credit { get; set; } = "";
    }
}
