using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Yata.Helpers;

namespace Yata.Services;

/// <summary>
/// Tracks billable freelance working time per client/project with UTC-anchored segments,
/// automatic idle-away detection, manual entries, and CSV export.
/// </summary>
public sealed class WorkTracker : IDisposable
{
  private readonly AppStore _store;
  private readonly object _lock = new();
  private Timer? _ticker;
  private DateTime? _awaySinceUtc;

  public TimeSpan? PendingIdleTrim { get; private set; }

  public event Action? Tick;
  public event Action? Changed;
  public event Action<HudMessage>? Message;

  public WorkTracker(AppStore store)
  {
    _store = store;
    EnsureDefaultProject();
  }

  public FreelanceData Data => _store.Data.Freelance;
  public string Currency => Data.CurrencySymbol;
  public IReadOnlyList<FreelanceProject> Projects => Data.Projects.Where(p => !p.Archived).ToList();

  public ActiveWorkSession? Active => Data.ActiveSession;
  public bool IsActive => Data.ActiveSession != null;
  public bool IsRunning => Data.ActiveSession is { IsPaused: false };
  public bool IsPaused => Data.ActiveSession is { IsPaused: true };

  public FreelanceProject? SelectedProject
  {
    get
    {
      EnsureDefaultProject();
      var id = Data.ActiveSession?.ProjectId ?? Data.SelectedProjectId;
      return Data.Projects.FirstOrDefault(p => p.Id == id && !p.Archived)
             ?? Data.Projects.FirstOrDefault(p => !p.Archived);
    }
  }

  public TimeSpan Elapsed
  {
    get
    {
      lock (_lock)
      {
        if (Data.ActiveSession is not { } session)
          return TimeSpan.Zero;
        double total = session.AccumulatedSeconds;
        if (!session.IsPaused && session.SegmentStartedUtc is DateTime started)
          total += Math.Max(0, (DateTime.UtcNow - started).TotalSeconds);
        return TimeSpan.FromSeconds(total);
      }
    }
  }

  public decimal CurrentSessionEarnings
  {
    get
    {
      var project = SelectedProject;
      if (project == null || project.HourlyRate <= 0)
        return 0m;
      return Math.Round((decimal)Elapsed.TotalHours * project.HourlyRate, 2);
    }
  }

  public void StartService()
  {
    lock (_lock)
    {
      if (IsRunning)
        EnsureTicker();
    }
  }

  public void Dispose()
  {
    lock (_lock)
    {
      _ticker?.Dispose();
      _ticker = null;
    }
  }

  public void SelectProject(Guid projectId)
  {
    lock (_lock)
    {
      if (Data.Projects.All(p => p.Id != projectId))
        return;
      Data.SelectedProjectId = projectId;
      if (Data.ActiveSession != null)
        Data.ActiveSession.ProjectId = projectId;
    }
    _store.SaveSoon();
    Changed?.Invoke();
  }

  public void UpdateActiveNote(string note)
  {
    lock (_lock)
    {
      if (Data.ActiveSession != null)
        Data.ActiveSession.Note = note;
    }
    _store.SaveSoon();
  }

  public void SetCurrency(string symbol)
  {
    if (string.IsNullOrWhiteSpace(symbol))
      return;
    Data.CurrencySymbol = symbol.Trim()[..Math.Min(4, symbol.Trim().Length)];
    _store.SaveSoon();
    Changed?.Invoke();
  }

  public FreelanceProject AddProject(string clientName, string projectName, decimal hourlyRate, string colorHex)
  {
    var project = new FreelanceProject
    {
      Id = Guid.NewGuid(),
      ClientName = clientName.Trim(),
      ProjectName = string.IsNullOrWhiteSpace(projectName) ? "General" : projectName.Trim(),
      HourlyRate = Math.Max(0m, hourlyRate),
      ColorHex = string.IsNullOrWhiteSpace(colorHex) ? "#34C759" : colorHex.Trim(),
    };

    lock (_lock)
    {
      Data.Projects.Add(project);
      Data.SelectedProjectId = project.Id;
      if (Data.ActiveSession != null)
        Data.ActiveSession.ProjectId = project.Id;
    }

    _store.SaveSoon();
    Changed?.Invoke();
    return project;
  }

  /// <summary>
  /// Removes a client/project from the active list. Projects with logged history are archived
  /// so past entries retain their color dot; unused projects are deleted permanently.
  /// </summary>
  public bool RemoveProject(Guid projectId)
  {
    lock (_lock)
    {
      // Do not remove a project that currently has an active running or paused timer.
      if (Data.ActiveSession?.ProjectId == projectId)
        return false;

      var project = Data.Projects.FirstOrDefault(p => p.Id == projectId);
      if (project == null)
        return false;

      bool hasEntries = Data.Entries.Any(e => e.ProjectId == projectId);
      if (hasEntries)
        project.Archived = true;
      else
        Data.Projects.Remove(project);

      EnsureDefaultProject();
      if (Data.SelectedProjectId == projectId ||
          Data.Projects.All(p => p.Id != Data.SelectedProjectId || p.Archived))
      {
        Data.SelectedProjectId = Data.Projects.FirstOrDefault(p => !p.Archived)?.Id;
      }
    }

    _store.SaveSoon();
    Changed?.Invoke();
    return true;
  }

  public void StartOrResume(string? note = null)
  {
    FreelanceProject? project;
    bool wasPaused = false;

    lock (_lock)
    {
      EnsureDefaultProject();
      project = SelectedProject;
      if (project == null)
        return;

      var nowUtc = DateTime.UtcNow;
      if (Data.ActiveSession == null)
      {
        Data.ActiveSession = new ActiveWorkSession
        {
          ProjectId = project.Id,
          Note = note?.Trim() ?? "",
          SessionStartedLocal = DateTime.Now,
          SegmentStartedUtc = nowUtc,
          AccumulatedSeconds = 0,
          IsPaused = false,
        };
      }
      else if (Data.ActiveSession.IsPaused)
      {
        wasPaused = true;
        if (note != null)
          Data.ActiveSession.Note = note.Trim();
        Data.ActiveSession.SegmentStartedUtc = nowUtc;
        Data.ActiveSession.IsPaused = false;
      }
      else
      {
        return;
      }

      PendingIdleTrim = null;
      _awaySinceUtc = null;
      EnsureTicker();
    }

    _store.SaveSoon();
    Changed?.Invoke();
    if (!wasPaused && project != null)
      Message?.Invoke(new HudMessage(Glyphs.Timer, project.DisplayName, Strings.Work_Started, DurationMs: 2200));
  }

  public void Pause()
  {
    lock (_lock)
    {
      if (Data.ActiveSession is not { IsPaused: false } session)
        return;

      if (session.SegmentStartedUtc is DateTime started)
        session.AccumulatedSeconds += Math.Max(0, (DateTime.UtcNow - started).TotalSeconds);

      session.SegmentStartedUtc = null;
      session.IsPaused = true;
      StopTicker();
    }

    _store.SaveSoon();
    Changed?.Invoke();
  }

  public WorkEntry? StopAndLog()
  {
    WorkEntry? entry = null;

    lock (_lock)
    {
      if (Data.ActiveSession is not { } session)
        return null;

      double totalSeconds = session.AccumulatedSeconds;
      if (!session.IsPaused && session.SegmentStartedUtc is DateTime started)
        totalSeconds += Math.Max(0, (DateTime.UtcNow - started).TotalSeconds);

      int roundedSeconds = (int)Math.Round(totalSeconds);
      var project = Data.Projects.FirstOrDefault(p => p.Id == session.ProjectId) ?? SelectedProject;

      if (roundedSeconds >= 5 && project != null)
      {
        entry = new WorkEntry
        {
          Id = Guid.NewGuid(),
          ProjectId = project.Id,
          ClientSnapshot = project.ClientName,
          ProjectSnapshot = project.ProjectName,
          Note = session.Note,
          StartLocal = session.SessionStartedLocal,
          EndLocal = DateTime.Now,
          DurationSeconds = roundedSeconds,
          HourlyRateSnapshot = project.HourlyRate,
          Billable = true,
        };
        Data.Entries.Insert(0, entry);
      }

      Data.ActiveSession = null;
      PendingIdleTrim = null;
      _awaySinceUtc = null;
      StopTicker();
    }

    _store.SaveNow();
    Changed?.Invoke();

    if (entry != null)
    {
      Message?.Invoke(new HudMessage(
          Glyphs.Timer,
          Strings.Work_Logged,
          FormatDurationShort(TimeSpan.FromSeconds(entry.DurationSeconds)),
          DurationMs: 3200,
          Important: true,
          Celebrate: true));
    }

    return entry;
  }

  public void AddManualEntry(Guid projectId, string note, int durationMinutes, DateTime? endLocal = null)
  {
    if (durationMinutes <= 0)
      return;

    lock (_lock)
    {
      var project = Data.Projects.FirstOrDefault(p => p.Id == projectId) ?? SelectedProject;
      if (project == null)
        return;

      var end = endLocal ?? DateTime.Now;
      var duration = TimeSpan.FromMinutes(durationMinutes);
      Data.Entries.Insert(0, new WorkEntry
      {
        Id = Guid.NewGuid(),
        ProjectId = project.Id,
        ClientSnapshot = project.ClientName,
        ProjectSnapshot = project.ProjectName,
        Note = note.Trim(),
        StartLocal = end - duration,
        EndLocal = end,
        DurationSeconds = (int)duration.TotalSeconds,
        HourlyRateSnapshot = project.HourlyRate,
        Billable = true,
      });
      Data.Entries.Sort((a, b) => b.StartLocal.CompareTo(a.StartLocal));
    }

    _store.SaveSoon();
    Changed?.Invoke();
  }

  public void RemoveEntry(Guid entryId)
  {
    lock (_lock)
    {
      Data.Entries.RemoveAll(e => e.Id == entryId);
    }
    _store.SaveSoon();
    Changed?.Invoke();
  }

  // ---- Idle Away / Return Hooks ---------------------------------------------------

  public void OnUserWentAway()
  {
    lock (_lock)
    {
      if (IsRunning && _awaySinceUtc == null)
        _awaySinceUtc = DateTime.UtcNow;
    }
  }

  public void OnUserReturned()
  {
    TimeSpan? awayDuration = null;
    lock (_lock)
    {
      if (!IsRunning || _awaySinceUtc is not DateTime awayAt)
      {
        _awaySinceUtc = null;
        return;
      }

      var elapsedAway = DateTime.UtcNow - awayAt;
      _awaySinceUtc = null;

      if (elapsedAway >= TimeSpan.FromMinutes(Data.IdleThresholdMinutes))
      {
        PendingIdleTrim = elapsedAway;
        awayDuration = elapsedAway;
      }
    }

    if (awayDuration is TimeSpan trim)
    {
      Changed?.Invoke();
      Message?.Invoke(new HudMessage(
          Glyphs.Timer,
          string.Format(Strings.Work_IdlePrompt, Math.Max(1, (int)Math.Round(trim.TotalMinutes))),
          DurationMs: 4500,
          Important: true,
          Tag: "work-idle"));
    }
  }

  public void DiscardPendingIdle()
  {
    lock (_lock)
    {
      if (PendingIdleTrim is not TimeSpan trim || Data.ActiveSession is not { } session)
      {
        PendingIdleTrim = null;
        return;
      }

      var nowUtc = DateTime.UtcNow;
      double currentTotal = session.AccumulatedSeconds;
      if (!session.IsPaused && session.SegmentStartedUtc is DateTime started)
        currentTotal += Math.Max(0, (nowUtc - started).TotalSeconds);

      session.AccumulatedSeconds = Math.Max(0, currentTotal - trim.TotalSeconds);
      if (!session.IsPaused)
        session.SegmentStartedUtc = nowUtc;
      PendingIdleTrim = null;
    }

    _store.SaveSoon();
    Changed?.Invoke();
    Tick?.Invoke();
  }

  public void KeepPendingIdle()
  {
    PendingIdleTrim = null;
    Changed?.Invoke();
  }

  // ---- Queries & CSV Export -------------------------------------------------------

  public IReadOnlyList<WorkEntry> EntriesForDate(DateTime localDate) =>
      Data.Entries
          .Where(e => e.StartLocal.Date == localDate.Date)
          .OrderByDescending(e => e.StartLocal)
          .ToList();

  public (TimeSpan Duration, decimal Earnings) TotalsForDate(DateTime localDate)
  {
    var entries = EntriesForDate(localDate);
    double seconds = entries.Sum(e => (double)e.DurationSeconds);
    decimal earnings = entries.Where(e => e.Billable)
        .Sum(e => Math.Round((decimal)(e.DurationSeconds / 3600.0) * e.HourlyRateSnapshot, 2));

    if (localDate.Date == DateTime.Today && IsActive)
    {
      seconds += Elapsed.TotalSeconds;
      earnings += CurrentSessionEarnings;
    }

    return (TimeSpan.FromSeconds(seconds), earnings);
  }

  public (TimeSpan Duration, decimal Earnings) TotalsThisWeek()
  {
    var today = DateTime.Today;
    int diff = (7 + (today.DayOfWeek - DayOfWeek.Monday)) % 7;
    var monday = today.AddDays(-diff);

    var entries = Data.Entries.Where(e => e.StartLocal.Date >= monday && e.StartLocal.Date <= today).ToList();
    double seconds = entries.Sum(e => (double)e.DurationSeconds);
    decimal earnings = entries.Where(e => e.Billable)
        .Sum(e => Math.Round((decimal)(e.DurationSeconds / 3600.0) * e.HourlyRateSnapshot, 2));

    if (IsActive)
    {
      seconds += Elapsed.TotalSeconds;
      earnings += CurrentSessionEarnings;
    }

    return (TimeSpan.FromSeconds(seconds), earnings);
  }

  public int ExportCsv(string filePath, int daysBack = 31)
  {
    var cutoff = DateTime.Today.AddDays(-daysBack);
    var rows = Data.Entries
        .Where(e => e.StartLocal.Date >= cutoff)
        .OrderBy(e => e.StartLocal)
        .ToList();

    var sb = new StringBuilder();
    sb.AppendLine("Date,Client,Project,Note,Start,End,DurationMinutes,DurationHours,HourlyRate,Currency,TotalAmount");

    foreach (var e in rows)
    {
      double minutes = Math.Round(e.DurationSeconds / 60.0, 2);
      double hours = Math.Round(e.DurationSeconds / 3600.0, 4);
      decimal total = e.Billable ? Math.Round((decimal)(e.DurationSeconds / 3600.0) * e.HourlyRateSnapshot, 2) : 0m;

      sb.AppendLine(string.Join(",",
          Csv(e.StartLocal.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
          Csv(e.ClientSnapshot),
          Csv(e.ProjectSnapshot),
          Csv(e.Note),
          Csv(e.StartLocal.ToString("HH:mm", CultureInfo.InvariantCulture)),
          Csv(e.EndLocal.ToString("HH:mm", CultureInfo.InvariantCulture)),
          minutes.ToString("0.##", CultureInfo.InvariantCulture),
          hours.ToString("0.####", CultureInfo.InvariantCulture),
          e.HourlyRateSnapshot.ToString("0.00", CultureInfo.InvariantCulture),
          Csv(Data.CurrencySymbol),
          total.ToString("0.00", CultureInfo.InvariantCulture)));
    }

    File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    return rows.Count;
  }

  public static string FormatStopwatch(TimeSpan span)
  {
    int totalHours = (int)span.TotalHours;
    return $"{totalHours:00}:{span.Minutes:00}:{span.Seconds:00}";
  }

  public static string FormatDurationShort(TimeSpan span)
  {
    int totalMinutes = (int)Math.Round(span.TotalMinutes);
    if (totalMinutes < 60)
      return $"{Math.Max(1, totalMinutes)}m";
    int h = totalMinutes / 60;
    int m = totalMinutes % 60;
    return m == 0 ? $"{h}h" : $"{h}h {m:00}m";
  }

  private void EnsureDefaultProject()
  {
    if (Data.Projects.Any(p => !p.Archived))
      return;

    var defaultProject = new FreelanceProject
    {
      Id = Guid.NewGuid(),
      ClientName = "Freelance",
      ProjectName = "Client Work",
      HourlyRate = 0m,
      ColorHex = "#34C759",
    };
    Data.Projects.Add(defaultProject);
    Data.SelectedProjectId = defaultProject.Id;
  }

  private void EnsureTicker()
  {
    _ticker ??= new Timer(_ => Tick?.Invoke(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
  }

  private void StopTicker()
  {
    _ticker?.Dispose();
    _ticker = null;
  }

  private static string Csv(string? value)
  {
    value ??= "";
    if (value.Contains('"') || value.Contains(',') || value.Contains('\n') || value.Contains('\r'))
      return $"\"{value.Replace("\"", "\"\"")}\"";
    return value;
  }
}