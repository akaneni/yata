using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Yata.Helpers;
using Yata.Services;

namespace Yata.Views;

public partial class WorkPage : UserControl
{
  private const string PlayGlyph = "\uF5B0";
  private const string PauseGlyph = "\uF8AE";

  private WorkTracker? _work;
  private bool _syncingUi;

  public event Action? KeyboardRequested;
  public event Action? KeyboardReleased;

  public bool HasDraft =>
      ProjectPickerDrawer.Visibility == Visibility.Visible ||
      NewProjectDrawer.Visibility == Visibility.Visible ||
      ManualEntryDrawer.Visibility == Visibility.Visible ||
      IsKeyboardFocusWithin;

  private sealed record ProjectChoiceRow(
      Guid Id,
      Brush DotBrush,
      string Name,
      string RateLabel,
      Visibility CheckVisibility,
      Visibility RemoveVisibility);

  private sealed record EntryRow(
      Guid Id,
      Brush DotBrush,
      string ProjectLabel,
      string NoteLabel,
      string TimeRange,
      string DurationAndEarn);

  public WorkPage()
  {
    InitializeComponent();
  }

  public void Attach(WorkTracker work)
  {
    _work = work;
    _work.Tick += () => Dispatcher.Post("work", UpdateTick);
    _work.Changed += () => Dispatcher.Post("work", RefreshAll);
    RefreshAll();
  }

  public void EndTyping()
  {
    if (Keyboard.FocusedElement is TextBox)
      Keyboard.ClearFocus();
    KeyboardReleased?.Invoke();
  }

  private void FocusBox(TextBox box)
  {
    KeyboardRequested?.Invoke();
    Dispatcher.InvokeAsync(() =>
    {
      if (!box.IsVisible)
        return;
      box.Focus();
      Keyboard.Focus(box);
      box.CaretIndex = box.Text.Length;
    }, DispatcherPriority.Input);
  }

  private void OnTextBoxMouseDown(object sender, MouseButtonEventArgs e)
  {
    if (sender is TextBox box && !box.IsKeyboardFocusWithin)
      FocusBox(box);
  }

  private void RefreshAll()
  {
    if (_work == null)
      return;

    _syncingUi = true;
    try
    {
      var project = _work.SelectedProject;
      if (project != null)
      {
        SelectedProjectText.Text = project.DisplayName;
        SelectedProjectDot.Fill = BrushFromHex(project.ColorHex);
      }

      string activeNote = _work.Active?.Note ?? "";
      if (NoteBox.Text != activeNote && !NoteBox.IsKeyboardFocusWithin)
        NoteBox.Text = activeNote;
      NotePlaceholder.Visibility = NoteBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

      PlayPauseWorkButton.Content = _work.IsRunning ? PauseGlyph : PlayGlyph;
      PlayPauseWorkButton.ToolTip = _work.IsRunning ? Strings.Work_Pause : Strings.Work_Start;
      StopWorkButton.Visibility = _work.IsActive ? Visibility.Visible : Visibility.Collapsed;

      if (_work.PendingIdleTrim is TimeSpan trim)
      {
        int mins = Math.Max(1, (int)Math.Round(trim.TotalMinutes));
        IdleBannerText.Text = string.Format(Strings.Work_IdlePrompt, mins);
        IdleBanner.Visibility = Visibility.Visible;
      }
      else
      {
        IdleBanner.Visibility = Visibility.Collapsed;
      }

      if (ProjectPickerDrawer.Visibility == Visibility.Visible)
        PopulateProjectChoices();

      UpdateTick();
      RefreshEntries();
    }
    finally
    {
      _syncingUi = false;
    }
  }

  private void PopulateProjectChoices()
  {
    if (_work == null)
      return;

    var currentId = _work.SelectedProject?.Id;
    var activeSessionProjectId = _work.Active?.ProjectId;
    ProjectChoicesList.ItemsSource = _work.Projects.Select(proj => new ProjectChoiceRow(
        proj.Id,
        BrushFromHex(proj.ColorHex),
        proj.DisplayName,
        proj.HourlyRate > 0 ? $"{_work.Currency}{proj.HourlyRate:0}/h" : "",
        proj.Id == currentId ? Visibility.Visible : Visibility.Hidden,
        proj.Id == activeSessionProjectId ? Visibility.Collapsed : Visibility.Visible)).ToList();
  }

  private void UpdateTick()
  {
    if (_work == null)
      return;

    StopwatchText.Text = WorkTracker.FormatStopwatch(_work.Elapsed);

    decimal sessionEarn = _work.CurrentSessionEarnings;
    if (_work.IsActive && sessionEarn > 0)
    {
      SessionEarnedText.Text = $"{_work.Currency}{sessionEarn:0.00}";
      SessionEarnedText.Visibility = Visibility.Visible;
    }
    else
    {
      SessionEarnedText.Visibility = Visibility.Collapsed;
    }

    var (todayDur, todayEarn) = _work.TotalsForDate(DateTime.Today);
    string summary = string.Format(Strings.Work_TodayTotal, WorkTracker.FormatDurationShort(todayDur));
    if (todayEarn > 0)
      summary += $" · {_work.Currency}{todayEarn:0.00}";
    TodaySummaryText.Text = summary;
  }

  private void RefreshEntries()
  {
    if (_work == null)
      return;

    var todayEntries = _work.EntriesForDate(DateTime.Today);
    EmptyLogText.Visibility = todayEntries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    var colorLookup = _work.Data.Projects.ToDictionary(p => p.Id, p => p.ColorHex);
    EntriesList.ItemsSource = todayEntries.Select(e =>
    {
      string hex = colorLookup.TryGetValue(e.ProjectId, out var c) ? c : "#34C759";
      string proj = string.IsNullOrWhiteSpace(e.ClientSnapshot)
              ? e.ProjectSnapshot
              : $"{e.ClientSnapshot} · {e.ProjectSnapshot}";
      string dur = WorkTracker.FormatDurationShort(TimeSpan.FromSeconds(e.DurationSeconds));
      decimal earned = e.Billable ? Math.Round((decimal)(e.DurationSeconds / 3600.0) * e.HourlyRateSnapshot, 2) : 0m;
      string right = earned > 0 ? $"{dur} · {_work.Currency}{earned:0.00}" : dur;

      return new EntryRow(
              e.Id,
              BrushFromHex(hex),
              proj,
              e.Note,
              $"{e.StartLocal:HH:mm}–{e.EndLocal:HH:mm}",
              right);
    }).ToList();
  }

  private void OnStartPauseClick(object sender, RoutedEventArgs e)
  {
    if (_work == null)
      return;
    if (_work.IsRunning)
      _work.Pause();
    else
      _work.StartOrResume(NoteBox.Text);
  }

  private void OnStopClick(object sender, RoutedEventArgs e) => _work?.StopAndLog();

  private void OnProjectPickerClick(object sender, RoutedEventArgs e)
  {
    if (_work == null)
      return;

    NewProjectDrawer.Visibility = Visibility.Collapsed;
    ManualEntryDrawer.Visibility = Visibility.Collapsed;

    bool open = ProjectPickerDrawer.Visibility != Visibility.Visible;
    if (open)
      PopulateProjectChoices();
    ProjectPickerDrawer.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
  }

  private void OnProjectPicked(object sender, RoutedEventArgs e)
  {
    if (sender is FrameworkElement { DataContext: ProjectChoiceRow row })
      _work?.SelectProject(row.Id);
    ProjectPickerDrawer.Visibility = Visibility.Collapsed;
  }

  private void OnRemoveProjectClick(object sender, RoutedEventArgs e)
  {
    if (sender is FrameworkElement { DataContext: ProjectChoiceRow row } && _work != null)
    {
      _work.RemoveProject(row.Id);
      PopulateProjectChoices();
    }
    e.Handled = true;
  }

  private void OnToggleNewProject(object sender, RoutedEventArgs e)
  {
    ProjectPickerDrawer.Visibility = Visibility.Collapsed;
    ManualEntryDrawer.Visibility = Visibility.Collapsed;
    bool open = NewProjectDrawer.Visibility != Visibility.Visible;
    NewProjectDrawer.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
    if (open && _work != null)
    {
      ClientNameBox.Text = "";
      ProjectNameBox.Text = "";
      CurrencyBox.Text = _work.Currency;
      RateBox.Text = "50";
      UpdateDrawerPlaceholders();
      FocusBox(ClientNameBox);
    }
    else
    {
      EndTyping();
    }
  }

  private void OnSaveProjectClick(object sender, RoutedEventArgs e)
  {
    if (_work == null)
      return;
    _work.SetCurrency(CurrencyBox.Text);
    decimal.TryParse(RateBox.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal rate);
    string color = ColorBlue.IsChecked == true ? "#0A84FF"
                 : ColorOrange.IsChecked == true ? "#FF9F0A"
                 : ColorPurple.IsChecked == true ? "#BF5AF2"
                 : "#34C759";
    _work.AddProject(ClientNameBox.Text, ProjectNameBox.Text, rate, color);
    NewProjectDrawer.Visibility = Visibility.Collapsed;
    EndTyping();
  }

  private void OnToggleManualEntry(object sender, RoutedEventArgs e)
  {
    ProjectPickerDrawer.Visibility = Visibility.Collapsed;
    NewProjectDrawer.Visibility = Visibility.Collapsed;
    bool open = ManualEntryDrawer.Visibility != Visibility.Visible;
    ManualEntryDrawer.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
    if (open)
    {
      ManualMinutesBox.Text = "30";
      ManualNoteBox.Text = NoteBox.Text;
      UpdateDrawerPlaceholders();
      FocusBox(ManualMinutesBox);
    }
    else
    {
      EndTyping();
    }
  }

  private void OnSaveManualClick(object sender, RoutedEventArgs e)
  {
    if (_work?.SelectedProject is not { } proj)
      return;
    if (int.TryParse(ManualMinutesBox.Text.Trim(), out int mins) && mins > 0)
      _work.AddManualEntry(proj.Id, ManualNoteBox.Text, mins);
    ManualEntryDrawer.Visibility = Visibility.Collapsed;
    EndTyping();
  }

  private void OnCancelDrawers(object sender, RoutedEventArgs e)
  {
    ProjectPickerDrawer.Visibility = Visibility.Collapsed;
    NewProjectDrawer.Visibility = Visibility.Collapsed;
    ManualEntryDrawer.Visibility = Visibility.Collapsed;
    EndTyping();
  }

  private void OnDeleteEntryClick(object sender, RoutedEventArgs e)
  {
    if (sender is FrameworkElement { DataContext: EntryRow row })
      _work?.RemoveEntry(row.Id);
  }

  private void OnDiscardIdleClick(object sender, RoutedEventArgs e) => _work?.DiscardPendingIdle();

  private void OnKeepIdleClick(object sender, RoutedEventArgs e) => _work?.KeepPendingIdle();

  private void OnExportCsvClick(object sender, RoutedEventArgs e)
  {
    if (_work == null)
      return;

    var dialog = new SaveFileDialog
    {
      Title = Strings.Work_ExportCsv,
      Filter = "CSV files (*.csv)|*.csv",
      FileName = $"Yata-Freelance-{DateTime.Now:yyyy-MM}.csv",
    };
    if (dialog.ShowDialog() == true)
      _work.ExportCsv(dialog.FileName);
  }

  private void OnNoteChanged(object sender, TextChangedEventArgs e)
  {
    NotePlaceholder.Visibility = NoteBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    if (!_syncingUi)
      _work?.UpdateActiveNote(NoteBox.Text);
  }

  private void OnDrawerTextChanged(object sender, TextChangedEventArgs e) => UpdateDrawerPlaceholders();

  private void UpdateDrawerPlaceholders()
  {
    ClientNamePlaceholder.Visibility = ClientNameBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    ProjectNamePlaceholder.Visibility = ProjectNameBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    RatePlaceholder.Visibility = RateBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    ManualNotePlaceholder.Visibility = ManualNoteBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
  }

  private void OnNoteKeyDown(object sender, KeyEventArgs e)
  {
    if (e.Key == Key.Enter)
    {
      if (_work != null && !_work.IsRunning)
        _work.StartOrResume(NoteBox.Text);
      EndTyping();
      e.Handled = true;
    }
    else if (e.Key == Key.Escape)
    {
      EndTyping();
      e.Handled = true;
    }
  }

  private void OnInputGotFocus(object sender, RoutedEventArgs e) => KeyboardRequested?.Invoke();

  private void OnInputLostFocus(object sender, RoutedEventArgs e)
  {
    if (!IsKeyboardFocusWithin)
      KeyboardReleased?.Invoke();
  }

  private static Brush BrushFromHex(string hex)
  {
    try
    {
      var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
      brush.Freeze();
      return brush;
    }
    catch
    {
      return Brushes.MediumSeaGreen;
    }
  }
}