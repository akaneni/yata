using System;
using System.Collections.Generic;
using System.Linq;
using Yata.Helpers;

namespace Yata.Services;

/// <summary>
/// Decides which notice the closed notch shows. Reminders (Important) are never lost: they wait
/// while the notch can't show them and take turns with each other. Status blips (volume, Caps
/// Lock...) only matter right now: they show at once, even over a reminder, which then comes back.
/// Ordinary transient notices that expire while waiting are dropped instead of shown late;
/// important reminders remain durable until displayed or replaced by a newer tag.
/// </summary>
internal sealed class HudQueue
{
    // Enough for a burst (several reminders at the same minute) without piling up a backlog.
    public const int MaxWaiting = 5;

    private readonly LinkedList<HudMessage> _waiting = new();
    private readonly Func<DateTime> _clock;

    /// <param name="clock">Current time; tests pass a fake one.</param>
    public HudQueue(Func<DateTime>? clock = null) => _clock = clock ?? (() => DateTime.Now);

    /// <summary>The notice on screen, or null.</summary>
    public HudMessage? Current { get; private set; }

    public int Waiting => _waiting.Count;

    /// <summary>A new notice. Returns what to show now, or null to leave the notch as it is.</summary>
    public HudMessage? Offer(HudMessage message, bool canShow)
    {
        // Newer news about the same thing makes the older one stale: replace whether waiting or on screen.
        if (message.Tag != null)
            Forget(message.Tag);
        bool replacesCurrent = message.Tag != null && Current?.Tag == message.Tag;

        if (!canShow)
        {
            if (message.Important)
            {
                Enqueue(message, first: false);
                DevTestConfig.Trace("hud-queue", $"Queued important message while cannot show: '{message.Text}' Tag={message.Tag} (waiting={_waiting.Count})");
            }
            else
            {
                DevTestConfig.Trace("hud-queue", $"Dropped transient message while cannot show: '{message.Text}'");
            }
            return null;
        }
        if (replacesCurrent)
        {
            DevTestConfig.Trace("hud-queue", $"Replacing active message with same Tag={message.Tag}: '{message.Text}'");
            return Current = message;
        }
        if (Current is { Important: true } current)
        {
            if (message.Important)
            {
                // Another reminder: it waits its turn instead of cutting this one short.
                Enqueue(message, first: false);
                DevTestConfig.Trace("hud-queue", $"Queued important message behind active reminder: '{message.Text}' (waiting={_waiting.Count})");
                return null;
            }
            // A blip answers something the user just did (pressed a volume key): it can't wait, and
            // the interrupted reminder is shown again right after it.
            Enqueue(current, first: true);
            DevTestConfig.Trace("hud-queue", $"Re-queued interrupted reminder '{current.Text}' ahead of transient '{message.Text}'");
        }
        return Current = message;
    }

    /// <summary>The current notice ran its time. Returns the next one, or null.</summary>
    public HudMessage? Finish()
    {
        Current = null;
        return Next();
    }

    /// <summary>
    /// The notch opened or hid while a notice was up: a reminder goes back to the front of the line,
    /// a blip is just dropped.
    /// </summary>
    public void Interrupt()
    {
        if (Current is { Important: true } current)
        {
            Enqueue(current, first: true);
            DevTestConfig.Trace("hud-queue", $"Interrupted active reminder; retained at front: '{current.Text}' (waiting={_waiting.Count})");
        }
        Current = null;
    }

    /// <summary>The notch can show notices again. Returns the next one if none is up.</summary>
    public HudMessage? Resume() => Current == null ? Next() : null;

    private void Forget(string tag)
    {
        for (var node = _waiting.First; node != null;)
        {
            var next = node.Next;
            if (node.Value.Tag == tag)
            {
                _waiting.Remove(node);
                DevTestConfig.Trace("hud-queue", $"Replaced pending message with Tag={tag}: '{node.Value.Text}'");
            }
            node = next;
        }
    }

    private HudMessage? Next()
    {
        var now = _clock();
        while (_waiting.First is { } first)
        {
            _waiting.RemoveFirst();
            // Important reminders are durable and never silently expired while waiting.
            if (!first.Value.Important && first.Value.Expires is DateTime expires && expires <= now)
            {
                DevTestConfig.Trace("hud-queue", $"Expired transient message while waiting: '{first.Value.Text}'");
                continue;
            }
            return Current = first.Value;
        }
        return null;
    }

    private void Enqueue(HudMessage message, bool first)
    {
        // The same reminder twice (a repeated nudge while the notch was open) only needs saying once.
        if (_waiting.FirstOrDefault(m => m.Kind == message.Kind && m.Text == message.Text) is { } same)
        {
            _waiting.Remove(same);
            DevTestConfig.Trace("hud-queue", $"Deduplicated pending message: '{message.Text}'");
        }
        if (first)
            _waiting.AddFirst(message);
        else
            _waiting.AddLast(message);

        // Over the limit: evict only non-important messages first so important reminders are never lost.
        while (_waiting.Count > MaxWaiting)
        {
            var victim = FindOldestNonImportant(skipFirst: first);
            if (victim == null)
                break; // All waiting items are Important: retain them rather than silently discarding.
            _waiting.Remove(victim);
            DevTestConfig.Trace("hud-queue", $"Evicted non-important message on overflow: '{victim.Value.Text}'");
        }
    }

    private LinkedListNode<HudMessage>? FindOldestNonImportant(bool skipFirst)
    {
        var node = skipFirst ? _waiting.First?.Next : _waiting.First;
        while (node != null)
        {
            if (!node.Value.Important)
                return node;
            node = node.Next;
        }
        return null;
    }
}