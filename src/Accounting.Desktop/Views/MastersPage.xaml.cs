using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Accounting.Core.Domain;
using Accounting.Core.Engine;
using Accounting.Data;

namespace Accounting.Desktop.Views;

/// <summary>
/// Company, party, ledger and bank masters (sections 7, 8, 13 and 14).
///
/// The party master is group-wide, with a per-company sub-ledger created for each
/// company it is linked to. That is how section 8's two requirements are met at
/// once: a party is entered once, and its balances stay separable by company.
/// </summary>
public partial class MastersPage : UserControl, IRefreshablePage
{
    private string? _editingCompanyId;
    private string? _editingPartyId;
    private readonly List<CheckBox> _companyChecks = new();

    public MastersPage()
    {
        InitializeComponent();
        Loaded += (_, _) => Refresh();
    }

    private AppSession Session => AppSession.Current;

    public void Refresh()
    {
        if (!AppSession.IsOpen) return;

        if (PartyClassificationBox.Items.Count == 0)
        {
            foreach (var value in Enum.GetValues<PartyClassification>())
                PartyClassificationBox.Items.Add(value.ToString());
            PartyClassificationBox.SelectedIndex = 0;

            PartyOpeningType.Items.Add("Debit (they owe us)");
            PartyOpeningType.Items.Add("Credit (we owe them)");
            PartyOpeningType.SelectedIndex = 0;

            foreach (var group in Enum.GetValues<LedgerGroup>())
                LedgerGroupBox.Items.Add(ChartOfAccounts.DisplayName(group) + $"  ({group})");
            LedgerGroupBox.SelectedIndex = 0;

            CompanyFyStart.SelectedDate = DefaultFinancialYearStart().ToDateTime(TimeOnly.MinValue);
        }

        LoadCompanies();
        LoadParties();
        LoadLedgers();
        LoadBanks();
    }

    private DateOnly DefaultFinancialYearStart()
    {
        var today = Session.Today;
        // Indian financial year runs April to March.
        return today.Month >= 4 ? new DateOnly(today.Year, 4, 1) : new DateOnly(today.Year - 1, 4, 1);
    }

    // =====================================================================
    // Companies
    // =====================================================================
    private void LoadCompanies()
    {
        CompanyGrid.ItemsSource = Session.Store.GetCompanies(includeInactive: true).Select(c => new
        {
            c.Id,
            c.Code,
            c.Name,
            FyText = c.FinancialYearLabel,
            CashText = Money.Format(Session.Store.GetGroupBalance(c.Id, LedgerGroup.Cash)),
            BankText = Money.Format(Session.Store.GetGroupBalance(c.Id, LedgerGroup.Bank)),
            StatusText = c.Status.ToString()
        }).ToList();

        BuildCompanyCheckList();
    }

    private void OnSaveCompany(object sender, RoutedEventArgs e)
    {
        try
        {
            Session.Gate.ThrowIfBlocked();

            var name = CompanyName.Text.Trim();
            var code = CompanyCode.Text.Trim();
            if (name.Length == 0) throw new AccountingException("Enter the company name.");
            if (code.Length == 0) throw new AccountingException("Enter a short code.");

            var fyStart = DateOnly.FromDateTime(
                CompanyFyStart.SelectedDate ?? DefaultFinancialYearStart().ToDateTime(TimeOnly.MinValue));

            var isNew = _editingCompanyId is null;
            var company = isNew
                ? new Company()
                : Session.Store.GetCompany(_editingCompanyId!) ?? new Company();

            company.Name = name;
            company.Code = code;
            company.Address = CompanyAddress.Text.Trim();
            company.Contact = CompanyContact.Text.Trim();
            company.Gstin = CompanyGstin.Text.Trim();
            company.FinancialYearStart = fyStart;
            company.FinancialYearEnd = fyStart.AddYears(1).AddDays(-1);
            company.Status = CompanyActive.IsChecked == true
                ? RecordStatus.Active : RecordStatus.Inactive;

            Session.Store.SaveCompany(company, Session.User.UserName);

            if (isNew)
            {
                // A new company gets the standard chart of accounts immediately,
                // so the first voucher can be entered without further setup.
                var openingCash = ParseAmount(CompanyOpeningCash.Text);
                foreach (var ledger in ChartOfAccounts.CreateDefaults(company.Id, openingCash))
                    Session.Store.SaveLedger(ledger, Session.User.UserName);
            }

            MessageBox.Show($"{company.Name} saved.", "Company",
                MessageBoxButton.OK, MessageBoxImage.Information);

            OnClearCompany(sender, e);
            Refresh();
        }
        catch (Exception ex) when (ex is AccountingException or InvalidOperationException
                                      or Microsoft.Data.Sqlite.SqliteException)
        {
            MessageBox.Show(FriendlyErrors.Describe(ex), "Company", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnEditCompany(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (CompanyGrid.SelectedItem is null) return;
        var id = CompanyGrid.SelectedItem.GetType().GetProperty("Id")?
            .GetValue(CompanyGrid.SelectedItem) as string;
        var company = id is null ? null : Session.Store.GetCompany(id);
        if (company is null) return;

        _editingCompanyId = company.Id;
        CompanyFormTitle.Text = "Edit " + company.Name;
        CompanyName.Text = company.Name;
        CompanyCode.Text = company.Code;
        CompanyAddress.Text = company.Address;
        CompanyContact.Text = company.Contact;
        CompanyGstin.Text = company.Gstin;
        CompanyFyStart.SelectedDate = company.FinancialYearStart.ToDateTime(TimeOnly.MinValue);
        CompanyActive.IsChecked = company.Status == RecordStatus.Active;
        CompanyOpeningCash.IsEnabled = false;
    }

    private void OnClearCompany(object sender, RoutedEventArgs e)
    {
        _editingCompanyId = null;
        CompanyFormTitle.Text = "New Company";
        CompanyName.Text = CompanyCode.Text = CompanyAddress.Text = "";
        CompanyContact.Text = CompanyGstin.Text = CompanyOpeningCash.Text = "";
        CompanyActive.IsChecked = true;
        CompanyOpeningCash.IsEnabled = true;
        CompanyFyStart.SelectedDate = DefaultFinancialYearStart().ToDateTime(TimeOnly.MinValue);
    }

    // =====================================================================
    // Parties
    // =====================================================================
    private void BuildCompanyCheckList()
    {
        _companyChecks.Clear();
        var panel = new StackPanel();

        foreach (var company in Session.Store.GetCompanies())
        {
            var check = new CheckBox
            {
                Content = company.Name,
                Tag = company.Id,
                Margin = new Thickness(0, 2, 0, 2)
            };
            _companyChecks.Add(check);
            panel.Children.Add(check);
        }

        PartyCompanyList.ItemsSource = null;
        PartyCompanyList.Items.Clear();
        PartyCompanyList.Items.Add(panel);
    }

    private void LoadParties()
    {
        var search = PartySearch.Text?.Trim();
        var parties = Session.Store.GetParties(includeInactive: true).AsEnumerable();

        if (!string.IsNullOrEmpty(search))
            parties = parties.Where(p =>
                p.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                p.Mobile.Contains(search, StringComparison.OrdinalIgnoreCase));

        PartyGrid.ItemsSource = parties.Select(p =>
        {
            var links = Session.Store.GetPartyLinks(partyId: p.Id);
            var balance = links.Sum(l => Session.Store.GetLedgerBalance(l.LedgerId));
            return new
            {
                p.Id,
                p.Name,
                p.Code,
                Classification = p.Classification.ToString(),
                p.Mobile,
                CompaniesText = string.Join(", ", links
                    .Select(l => Session.Store.GetCompany(l.CompanyId)?.Code)
                    .Where(c => c is not null)),
                BalanceText = Money.FormatDrCr(balance)
            };
        }).ToList();
    }

    private void OnPartySearch(object sender, TextChangedEventArgs e) => LoadParties();

    private void OnSaveParty(object sender, RoutedEventArgs e)
    {
        try
        {
            Session.Gate.ThrowIfBlocked();

            var name = PartyName.Text.Trim();
            if (name.Length == 0) throw new AccountingException("Enter the party name.");

            var selectedCompanies = _companyChecks
                .Where(c => c.IsChecked == true)
                .Select(c => (string)c.Tag!)
                .ToList();

            if (selectedCompanies.Count == 0)
                throw new AccountingException(
                    "Tick at least one company. A party has to be linked to a company before " +
                    "any transaction can be recorded against it.");

            var classification = Enum.Parse<PartyClassification>(
                PartyClassificationBox.SelectedItem?.ToString() ?? "Debtor");

            var party = _editingPartyId is null
                ? new Party()
                : Session.Store.GetParty(_editingPartyId) ?? new Party();

            party.Name = name;
            party.Code = PartyCode.Text.Trim();
            party.Classification = classification;
            party.Mobile = PartyMobile.Text.Trim();
            party.Email = PartyEmail.Text.Trim();
            party.Gstin = PartyGstin.Text.Trim();
            party.Address = PartyAddress.Text.Trim();

            var opening = ParseAmount(PartyOpening.Text);
            if (PartyOpeningType.SelectedIndex == 1) opening = -opening;

            // A sub-ledger per company per side. A party that both buys and sells
            // gets two, so a receivable is never netted against a payable.
            // The ledgers are collected, not saved here. ledger.party_id
            // references party(id), so writing a sub-ledger before its party
            // violates the foreign key. SavePartyWithLedgers writes all three in
            // the right order, in one transaction.
            var links = new List<PartyCompanyLink>();
            var newLedgers = new List<Ledger>();
            var existing = Session.Store.GetPartyLinks(partyId: party.Id).ToList();

            foreach (var companyId in selectedCompanies)
            {
                var sides = classification switch
                {
                    PartyClassification.Debtor => new[] { LedgerGroup.SundryDebtors },
                    PartyClassification.Creditor => new[] { LedgerGroup.SundryCreditors },
                    _ => new[] { LedgerGroup.SundryDebtors, LedgerGroup.SundryCreditors }
                };

                foreach (var group in sides)
                {
                    var already = existing.FirstOrDefault(l =>
                        l.CompanyId == companyId &&
                        Session.Store.GetLedger(l.LedgerId)?.Group == group);

                    if (already is not null)
                    {
                        already.OpeningBalance = opening;
                        links.Add(already);
                        continue;
                    }

                    var suffix = group == LedgerGroup.SundryCreditors ? " (Payable)" : "";
                    var ledger = new Ledger
                    {
                        CompanyId = companyId,
                        Name = name + suffix,
                        Group = group,
                        OpeningBalance = group == LedgerGroup.SundryDebtors ? opening : -opening,
                        PartyId = party.Id
                    };
                    newLedgers.Add(ledger);

                    links.Add(new PartyCompanyLink
                    {
                        PartyId = party.Id,
                        CompanyId = companyId,
                        LedgerId = ledger.Id,
                        OpeningBalance = ledger.OpeningBalance
                    });
                }
            }

            Session.Store.SavePartyWithLedgers(party, newLedgers, links, Session.User.UserName);

            MessageBox.Show($"{party.Name} saved and linked to {selectedCompanies.Count} company(s).",
                "Party", MessageBoxButton.OK, MessageBoxImage.Information);

            OnClearParty(sender, e);
            Refresh();
        }
        catch (Exception ex) when (ex is AccountingException or InvalidOperationException
                                      or Microsoft.Data.Sqlite.SqliteException)
        {
            MessageBox.Show(FriendlyErrors.Describe(ex), "Party", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnEditParty(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (PartyGrid.SelectedItem is null) return;
        var id = PartyGrid.SelectedItem.GetType().GetProperty("Id")?
            .GetValue(PartyGrid.SelectedItem) as string;
        var party = id is null ? null : Session.Store.GetParty(id);
        if (party is null) return;

        _editingPartyId = party.Id;
        PartyFormTitle.Text = "Edit " + party.Name;
        PartyName.Text = party.Name;
        PartyCode.Text = party.Code;
        PartyMobile.Text = party.Mobile;
        PartyEmail.Text = party.Email;
        PartyGstin.Text = party.Gstin;
        PartyAddress.Text = party.Address;
        PartyClassificationBox.SelectedItem = party.Classification.ToString();

        var linked = Session.Store.GetPartyLinks(partyId: party.Id)
            .Select(l => l.CompanyId).ToHashSet(StringComparer.Ordinal);
        foreach (var check in _companyChecks)
            check.IsChecked = linked.Contains((string)check.Tag!);
    }

    private void OnClearParty(object sender, RoutedEventArgs e)
    {
        _editingPartyId = null;
        PartyFormTitle.Text = "New Party";
        PartyName.Text = PartyCode.Text = PartyMobile.Text = "";
        PartyEmail.Text = PartyGstin.Text = PartyAddress.Text = PartyOpening.Text = "";
        PartyClassificationBox.SelectedIndex = 0;
        PartyOpeningType.SelectedIndex = 0;
        foreach (var check in _companyChecks) check.IsChecked = false;
    }

    // =====================================================================
    // Ledgers and banks
    // =====================================================================
    private void LoadLedgers()
    {
        var companyId = Session.ActiveCompanyId;
        if (companyId is null)
        {
            LedgerGrid.ItemsSource = null;
            return;
        }

        LedgerGrid.ItemsSource = Session.Store.GetLedgers(companyId, includeInactive: true)
            .Where(l => l.PartyId is null)
            .Select(l => new
            {
                l.Name,
                GroupText = ChartOfAccounts.DisplayName(l.Group),
                OpeningText = Money.FormatDrCr(l.OpeningBalance),
                BalanceText = Money.FormatDrCr(Session.Store.GetLedgerBalance(l.Id)),
                SystemText = l.IsSystem ? "Yes" : ""
            }).ToList();
    }

    private void OnSaveLedger(object sender, RoutedEventArgs e)
    {
        try
        {
            Session.Gate.ThrowIfBlocked();

            var companyId = Session.ActiveCompanyId
                ?? throw new AccountingException("Select a single company before adding a ledger.");

            var name = LedgerName.Text.Trim();
            if (name.Length == 0) throw new AccountingException("Enter the ledger name.");

            var selected = LedgerGroupBox.SelectedItem?.ToString() ?? "";
            var start = selected.LastIndexOf('(');
            var groupName = start >= 0 ? selected[(start + 1)..].TrimEnd(')') : selected;
            var group = Enum.Parse<LedgerGroup>(groupName);

            Session.Store.SaveLedger(new Ledger
            {
                CompanyId = companyId,
                Name = name,
                Group = group,
                OpeningBalance = ParseAmount(LedgerOpening.Text)
            }, Session.User.UserName);

            LedgerName.Text = LedgerOpening.Text = "";
            Refresh();
        }
        catch (Exception ex) when (ex is AccountingException or InvalidOperationException
                                      or Microsoft.Data.Sqlite.SqliteException)
        {
            MessageBox.Show(FriendlyErrors.Describe(ex), "Ledger", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void LoadBanks()
    {
        var companyId = Session.ActiveCompanyId;
        if (companyId is null)
        {
            BankGrid.ItemsSource = null;
            return;
        }

        BankGrid.ItemsSource = Session.Store.GetBankAccounts(companyId, includeInactive: true)
            .Select(b => new
            {
                b.DisplayName,
                b.BankName,
                b.MaskedAccountNumber,
                b.Ifsc,
                BalanceText = Money.Format(Session.Store.GetLedgerBalance(b.LedgerId))
            }).ToList();
    }

    private void OnSaveBank(object sender, RoutedEventArgs e)
    {
        try
        {
            Session.Gate.ThrowIfBlocked();

            var companyId = Session.ActiveCompanyId
                ?? throw new AccountingException("Select a single company before adding a bank account.");

            var bankName = BankName.Text.Trim();
            var display = BankDisplay.Text.Trim();
            if (bankName.Length == 0) throw new AccountingException("Enter the bank name.");
            if (display.Length == 0) display = bankName;

            // A bank account is a ledger with a record of the account details
            // beside it, so every bank movement posts through the same engine.
            var ledger = new Ledger
            {
                CompanyId = companyId,
                Name = display,
                Group = LedgerGroup.Bank,
                OpeningBalance = ParseAmount(BankOpening.Text)
            };
            Session.Store.SaveLedger(ledger, Session.User.UserName);

            Session.Store.SaveBankAccount(new BankAccount
            {
                CompanyId = companyId,
                LedgerId = ledger.Id,
                BankName = bankName,
                DisplayName = display,
                AccountNumber = BankAccountNo.Text.Trim(),
                Ifsc = BankIfsc.Text.Trim()
            }, Session.User.UserName);

            BankName.Text = BankDisplay.Text = BankAccountNo.Text = "";
            BankIfsc.Text = BankOpening.Text = "";
            Refresh();
        }
        catch (Exception ex) when (ex is AccountingException or InvalidOperationException
                                      or Microsoft.Data.Sqlite.SqliteException)
        {
            MessageBox.Show(FriendlyErrors.Describe(ex), "Bank account", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static decimal ParseAmount(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0m;
        var cleaned = text.Replace(",", "").Replace("\u20B9", "").Trim();
        return decimal.TryParse(cleaned, NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? Money.Round(value) : 0m;
    }
}
