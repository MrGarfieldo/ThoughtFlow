using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace ThoughtFlow;

/// <summary>Picks reading direction from the first strongly directional letter (Arabic, Persian, Urdu, Hebrew → right-to-left).</summary>
internal static class TextDirection
{
    public static bool IsRtl(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        foreach (var c in text)
        {
            if (IsRtlChar(c)) return true;
            if (char.IsLetter(c)) return false;
        }
        return false;
    }

    public static FlowDirection For(string? text) => IsRtl(text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    private static bool IsRtlChar(char c) =>
        c is >= '֐' and <= 'ࣿ'   // Hebrew, Arabic, Syriac, Thaana, NKo, Samaritan, Arabic Extended
          or >= 'יִ' and <= '﷿'   // Hebrew + Arabic presentation forms A
          or >= 'ﹰ' and <= '﻿';  // Arabic presentation forms B
}

/// <summary>Binding converter: string → FlowDirection.</summary>
public sealed class TextDirectionConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => TextDirection.For(value as string);
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Attached behaviour: a TextBox flips to right-to-left as soon as you start typing Arabic, and back for English.</summary>
public static class AutoDirection
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(AutoDirection), new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box) return;
        box.TextChanged -= Update;
        if ((bool)e.NewValue)
        {
            box.TextChanged += Update;
            Apply(box);
        }
    }

    private static void Update(object sender, TextChangedEventArgs e) => Apply((TextBox)sender);

    private static void Apply(TextBox box)
    {
        var direction = TextDirection.For(box.Text);
        if (box.FlowDirection != direction) box.FlowDirection = direction;
    }
}
