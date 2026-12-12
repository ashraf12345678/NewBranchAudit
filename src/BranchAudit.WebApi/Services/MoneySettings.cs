using System.Globalization;
using BranchAudit.Domain.Entities;
using BranchAudit.WebApi.Localization;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-21: the company's currency + VAT, shared by every module (maintenance, sales…). The values still live in
/// the single MaintenanceSettings row (edited on «إعدادات الصيانة»), so nothing about maintenance changed — this is
/// only the shared read path. Never hard-code «ر.س» / "SAR" / 15% anywhere.
/// </summary>
public sealed record MoneySettings(string CurrencySymbolAr, string CurrencyCodeEn, decimal VatRatePercent)
{
    public static MoneySettings From(MaintenanceSettings s) => new(s.CurrencySymbolAr, s.CurrencyCodeEn, s.VatRatePercent);
}

public interface IMoneySettingsService
{
    Task<MoneySettings> GetAsync(CancellationToken cancellationToken = default);
}

public class MoneySettingsService : IMoneySettingsService
{
    private readonly IMaintenanceSettingsService _settings;

    public MoneySettingsService(IMaintenanceSettingsService settings)
    {
        _settings = settings;
    }

    public async Task<MoneySettings> GetAsync(CancellationToken cancellationToken = default) =>
        MoneySettings.From(await _settings.GetAsync(cancellationToken));
}

/// <summary>2026-10-21: money formatting shared by the modules (MaintenanceText.Money/Currency delegate here).</summary>
public static class MoneyText
{
    /// <summary>Currency as shown in the current UI language: «ر.س» in Arabic, "SAR" in English.</summary>
    public static string Currency(MoneySettings s) => UiLanguage.IsEnglish ? s.CurrencyCodeEn : s.CurrencySymbolAr;

    /// <summary>«3,200 ر.س» / "SAR 3,200" — digits always Latin, decimals only when there are any.</summary>
    public static string Money(decimal amount, MoneySettings s)
    {
        var number = amount.ToString("#,0.##", CultureInfo.InvariantCulture);
        return UiLanguage.IsEnglish ? $"{s.CurrencyCodeEn} {number}" : $"{number} {s.CurrencySymbolAr}";
    }

    /// <summary>«3,742.00» — always two decimals, Latin digits (sales tables / inputs).</summary>
    public static string Amount(decimal amount) => amount.ToString("#,0.00", CultureInfo.InvariantCulture);

    /// <summary>«3,742.00 ر.س» / "SAR 3,742.00" — always two decimals.</summary>
    public static string Money2(decimal amount, MoneySettings s) =>
        UiLanguage.IsEnglish ? $"{s.CurrencyCodeEn} {Amount(amount)}" : $"{Amount(amount)} {s.CurrencySymbolAr}";
}
