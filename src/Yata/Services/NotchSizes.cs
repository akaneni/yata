using System;

namespace Yata.Services;

/// <summary>
/// How big the notch is drawn (Settings → Size) and the caps on its shape (max width and height).
/// The size scales everything in the notch, text included; the caps are in px on screen, so they mean
/// the same at every size. The open notch never goes below what its pages need (MainWindow.UpdateTargets).
/// </summary>
public static class NotchSizes
{
    public const string Small = "small";
    public const string Medium = "medium";
    public const string Large = "large";

    public static readonly string[] All = [Small, Medium, Large];

    // The open notch is 520 wide and up to 300 tall at Medium; at Large (×1.2) that's 624 × 360.
    // These limits are past that, so the default value of each cap changes nothing.
    public const int MaxWidthLimit = 640;
    public const int MaxHeightLimit = 360;
    public const int MinMaxWidth = 300;
    public const int MinMaxHeight = 200;

    public static string Normalize(string? size) =>
        Array.IndexOf(All, size?.ToLowerInvariant()) >= 0 ? size!.ToLowerInvariant() : Medium;

    public static double Scale(string? size) => Normalize(size) switch
    {
        Small => 0.85,
        Large => 1.2,
        _ => 1.0,
    };

    public static string Label(string? size) => Normalize(size) switch
    {
        Small => Strings.Settings_NotchSizeSmall,
        Large => Strings.Settings_NotchSizeLarge,
        _ => Strings.Settings_NotchSizeMedium,
    };
}
