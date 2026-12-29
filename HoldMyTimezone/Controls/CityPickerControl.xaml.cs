// SPDX-License-Identifier: MIT
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using HoldMyTimezone.Application;
using HoldMyTimezone.Services;
using Windows.System;

namespace HoldMyTimezone.Controls;

/// <summary>Collects a city from a supplied offline catalog without owning persistence or location detection.</summary>
public sealed partial class CityPickerControl : UserControl
{
    #region Fields

    private List<CityOption> _options = [];
    private CompareInfo _searchComparer = CultureInfo.InvariantCulture.CompareInfo;
    private CityOption? SelectedCity => CityList.SelectedItem as CityOption;

    #endregion

    #region Implementation

    /// <summary>Publishes the selected catalog city.</summary>
    public event SelectionChangedEventHandler? SelectionChanged;

    /// <summary>Requests confirmation of the keyboard-selected catalog match.</summary>
    public event RoutedEventHandler? ConfirmRequested;

    #endregion

    #region Initialization

    /// <summary>Creates an empty reusable city selector.</summary>
    public CityPickerControl() => InitializeComponent();

    #endregion

    #region Implementation

    /// <summary>Gets the chosen identifier, or null until a catalog item is selected.</summary>
    public string? SelectedCityId => SelectedCity?.Id;

    /// <summary>Gets the chosen display name.</summary>
    public string? SelectedDisplayName => SelectedCity?.Name;

    /// <summary>Displays the supplied catalog and an optional suggestion that the user can replace.</summary>
    public void ApplyCities(IReadOnlyList<WorldClockCitySummary> cities, LocalizationService strings, string? selectedCityId = null)
    {
        var cityOptions = cities.Select(city =>
        {
            var countryKey = "Calendar.Country." + city.CountryCode;
            var country = strings.TryTranslate(countryKey, out var localized) ? localized : city.CountryCode;
            return new CityOption(city.Id, city.Name, $"{country} · {city.TimeZoneId}",
                $"{city.Name} {country} {city.CountryCode} {city.TimeZoneId} {city.Id}");
        });
        var displayNameComparer = StringComparer.Create(strings.Culture, ignoreCase: true);
        _searchComparer = strings.Culture.CompareInfo;

        _options = cityOptions
            .OrderBy(city => city.Name, displayNameComparer)
            .ThenBy(city => city.Context, displayNameComparer)
            .ThenBy(city => city.Id, StringComparer.Ordinal)
            .ToList();
        var searchLabel = strings.Translate("WorldClock.SearchCity");
        CitySearchBox.PlaceholderText = searchLabel;
        NoResultsText.Text = strings.Translate("WorldClock.CitySearchEmpty");
        AutomationProperties.SetName(CitySearchBox, searchLabel);
        AutomationProperties.SetName(CityList, strings.Translate("WorldClock.PickerTitle"));
        FilterCities(selectedCityId);
    }

    /// <summary>Removes an already-added city while keeping the rest of the catalog available.</summary>
    public void RemoveCity(string cityId)
    {
        _options.RemoveAll(city => city.Id == cityId);
        FilterCities(null);
    }

    /// <summary>Moves keyboard focus to the searchable catalog.</summary>
    public void FocusPicker()
    {
        CitySearchBox.Focus(FocusState.Programmatic);
        CitySearchBox.SelectAll();
    }

    private void CitySearchBox_TextChanged(object sender, TextChangedEventArgs args) => FilterCities(SelectedCityId);

    private void FilterCities(string? selectedCityId)
    {
        var terms = CitySearchBox.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var results = _options.Where(city => terms.All(term => _searchComparer.IndexOf(
            city.SearchText, term, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0)).ToArray();
        CityList.ItemsSource = results;
        CityList.SelectedItem = results.FirstOrDefault(city => city.Id == selectedCityId)
            ?? (terms.Length > 0 && results.Length == 1 ? results[0] : null);
        NoResultsText.Visibility = results.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Moves from the search field to its matches or confirms one unambiguous result.</summary>
    private void CitySearchBox_KeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key is not (VirtualKey.Enter or VirtualKey.Down) || CityList.Items.Count == 0) return;
        args.Handled = true;
        if (args.Key == VirtualKey.Enter && CityList.Items.Count == 1 && SelectedCity is not null)
        {
            ConfirmRequested?.Invoke(this, args);
            return;
        }
        if (SelectedCity is null) CityList.SelectedIndex = 0;
        CityList.ScrollIntoView(CityList.SelectedItem);
        CityList.Focus(FocusState.Keyboard);
    }

    /// <summary>Confirms a selected list result without requiring the pointer.</summary>
    private void CityList_KeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Enter || SelectedCity is null) return;
        args.Handled = true;
        ConfirmRequested?.Invoke(this, args);
    }

    /// <summary>Publishes the city selected in the picker.</summary>
    private void CityList_SelectionChanged(object sender, SelectionChangedEventArgs args) => SelectionChanged?.Invoke(this, args);

    /// <summary>Carries a selectable city's display text and catalog identity.</summary>
    private sealed record CityOption(string Id, string Name, string Context, string SearchText);

    #endregion
}
