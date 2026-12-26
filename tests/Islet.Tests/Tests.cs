using Islet.Core;

namespace Islet.Tests;

public static class Tests
{
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);
    private static void Equal<T>(T expected, T actual) { if (!Equals(expected, actual)) throw new Exception($"expected {expected}, got {actual}"); }
    private static void True(bool ok, string why = "condition was false") { if (!ok) throw new Exception(why); }
    private static Alert Volume(double v) => new(AlertKind.Volume, "Volume", Level: v);
    private static Alert Note(string t) => new(AlertKind.Notification, t);

    // ---- springs

    public static void Spring_arrives_and_stops()
    {
        foreach (var damping in new[] { 0.3, 0.7, 1.0 })
        {
            var s = new Spring(0) { Target = 100 };
            s.Tune(0.4, damping);
            for (int i = 0; i < 1000 && !s.IsSettled; i++) s.Step(1 / 60d);
            True(s.IsSettled, $"damping {damping} never settled");
            Equal(100d, s.Value);
        }
    }

    public static void Spring_is_frame_rate_independent()
    {
        Spring Run(int fps) { var s = new Spring(0) { Target = 100 }; s.Tune(0.5, 0.7); for (int i = 0; i < fps / 5; i++) s.Step(1d / fps); return s; }
        True(Math.Abs(Run(30).Value - Run(240).Value) < 1e-6, "30 and 240 fps disagree");
    }

    public static void Spring_survives_a_long_stall()
    {
        var s = new Spring(0) { Target = 100 };
        s.Tune(0.1, 0.5);
        s.Step(30);
        Equal(100d, s.Value);
    }

    public static void Critically_damped_spring_never_overshoots()
    {
        var s = new Spring(0) { Target = 100 };
        s.Tune(0.4, 1);
        for (int i = 0; i < 500; i++) { s.Step(1 / 120d); True(s.Value <= 100, "overshot"); }
    }

    // ---- what the island shows

    public static void Starts_idle_and_can_hide_when_idle()
    {
        var s = new IslandState();
        Equal(PresentationMode.Idle, s.Current.Mode);
        s.SetIdleHiding(true, false);
        Equal(PresentationMode.Hidden, s.Current.Mode);
        s.SetIdleHiding(true, true);
        Equal(PresentationMode.Idle, s.Current.Mode);
    }

    public static void Timer_outranks_media_and_media_becomes_the_bubble()
    {
        var s = new IslandState();
        s.SetActivity(ActivityKind.Media, true);
        s.SetActivity(ActivityKind.Timer, true);
        Equal(ActivityKind.Timer, s.Current.Primary);
        Equal(ActivityKind.Media, s.Current.Secondary);
        s.SetActivity(ActivityKind.Timer, false);
        Equal(ActivityKind.Media, s.Current.Primary);
        Equal(null, s.Current.Secondary);
    }

    public static void Alert_shows_then_returns_to_compact()
    {
        var s = new IslandState();
        s.SetActivity(ActivityKind.Media, true);
        s.Post(Note("a"), S(3), S(0));
        Equal(PresentationMode.Alert, s.Current.Mode);
        s.Tick(S(2.9));
        Equal(PresentationMode.Alert, s.Current.Mode);
        s.Tick(S(3));
        Equal(PresentationMode.Compact, s.Current.Mode);
    }

    public static void Holding_a_volume_key_extends_one_alert()
    {
        var s = new IslandState();
        s.Post(Volume(0.1), S(2), S(0));
        s.Post(Volume(0.2), S(2), S(1));
        s.Tick(S(2.5));
        Equal(0.2, s.Current.Alert!.Level);
        s.Tick(S(3));
        Equal(PresentationMode.Idle, s.Current.Mode);
    }

    public static void Volume_interrupts_a_notification_which_then_comes_back()
    {
        var s = new IslandState();
        s.Post(Note("a"), S(5), S(0));
        s.Post(Volume(0.5), S(1), S(1));
        Equal(AlertKind.Volume, s.Current.Alert!.Kind);
        s.Tick(S(2));
        Equal("a", s.Current.Alert!.Title);
        s.Tick(S(6));
        Equal(PresentationMode.Idle, s.Current.Mode);
    }

    public static void Notifications_queue_in_order()
    {
        var s = new IslandState();
        foreach (var t in new[] { "a", "b", "c" }) s.Post(Note(t), S(2), S(0));
        Equal("a", s.Current.Alert!.Title);
        s.Tick(S(2)); Equal("b", s.Current.Alert!.Title);
        s.Tick(S(4)); Equal("c", s.Current.Alert!.Title);
    }

    public static void Hovering_an_alert_holds_it()
    {
        var s = new IslandState();
        s.Post(Note("a"), S(2), S(0));
        s.Hold(true, S(1));
        s.Tick(S(10));
        Equal(PresentationMode.Alert, s.Current.Mode);
        s.Hold(false, S(10));
        s.Tick(S(10.9)); Equal(PresentationMode.Alert, s.Current.Mode);
        s.Tick(S(11)); Equal(PresentationMode.Idle, s.Current.Mode);
    }

    public static void Volume_does_not_disturb_the_expanded_island_but_notifications_wait()
    {
        var s = new IslandState();
        s.SetExpanded(true, S(0));
        s.Post(Volume(0.5), S(2), S(1));
        s.Post(Note("a"), S(2), S(1));
        Equal(PresentationMode.Expanded, s.Current.Mode);
        s.SetExpanded(false, S(2));
        Equal("a", s.Current.Alert!.Title);
    }

    public static void Skipping_a_track_in_the_open_island_is_not_announced_afterwards()
    {
        var s = new IslandState();
        s.SetExpanded(true, S(0));
        s.Post(new Alert(AlertKind.Track, "Song"), S(3), S(1));
        s.SetExpanded(false, S(2));
        Equal(PresentationMode.Idle, s.Current.Mode);
    }

    public static void Stale_notifications_are_dropped()
    {
        var s = new IslandState();
        s.SetExpanded(true, S(0));
        s.Post(Note("a"), S(2), S(0));
        s.SetExpanded(false, S(60));
        Equal(PresentationMode.Idle, s.Current.Mode);
    }

    public static void Finished_timer_stays_until_dismissed_and_beats_everything()
    {
        var s = new IslandState();
        s.SetExpanded(true, S(0));
        s.Post(new Alert(AlertKind.TimerDone, "Timer"), S(1), S(1));
        Equal(AlertKind.TimerDone, s.Current.Alert!.Kind);
        s.Post(Volume(0.5), S(1), S(2));
        s.Tick(S(500));
        Equal(AlertKind.TimerDone, s.Current.Alert!.Kind);
        s.Dismiss(S(501));
        Equal(PresentationMode.Idle, s.Current.Mode);
    }

    public static void Finished_timer_waits_for_full_screen_to_end()
    {
        var s = new IslandState();
        s.SetSuppressed(true, S(0));
        s.Post(new Alert(AlertKind.TimerDone, "Timer"), S(1), S(1));
        Equal(PresentationMode.Hidden, s.Current.Mode);
        s.SetSuppressed(false, S(90));
        Equal(AlertKind.TimerDone, s.Current.Alert!.Kind);
    }

    public static void Full_screen_hides_everything()
    {
        var s = new IslandState();
        s.SetActivity(ActivityKind.Media, true);
        s.SetExpanded(true, S(0));
        s.SetSuppressed(true, S(1));
        Equal(PresentationMode.Hidden, s.Current.Mode);
        s.SetSuppressed(false, S(2));
        Equal(PresentationMode.Compact, s.Current.Mode);
    }

    public static void Random_use_never_gets_stuck()
    {
        var r = new Random(7);
        for (int run = 0; run < 300; run++)
        {
            var s = new IslandState();
            double t = 0;
            for (int i = 0; i < 200; i++)
            {
                t += r.NextDouble();
                switch (r.Next(9))
                {
                    case 0: s.Post(Note("n"), S(2), S(t)); break;
                    case 1: s.Post(Volume(r.NextDouble()), S(1), S(t)); break;
                    case 2: s.SetExpanded(r.Next(2) == 0, S(t)); break;
                    case 3: s.SetSuppressed(r.Next(2) == 0, S(t)); break;
                    case 4: s.SetActivity((ActivityKind)r.Next(3), r.Next(2) == 0); break;
                    case 5: s.Hold(r.Next(2) == 0, S(t)); break;
                    case 6: s.Dismiss(S(t)); break;
                    case 7: s.Post(new Alert(AlertKind.TimerDone, "T"), S(1), S(t)); break;
                    default: s.Tick(S(t)); break;
                }
            }
            foreach (var k in Enum.GetValues<ActivityKind>()) s.SetActivity(k, false);
            s.Hold(false, S(t)); s.SetSuppressed(false, S(t)); s.SetExpanded(false, S(t));
            for (int i = 0; i < 20; i++) { s.Dismiss(S(t += 5)); s.Tick(S(t += 5)); }
            Equal(PresentationMode.Idle, s.Current.Mode);
        }
    }

    // ---- clocks

    public static void Countdown_pauses_resumes_and_fires_once()
    {
        var c = new Countdown();
        c.Start(S(60), S(0));
        c.Pause(S(20));
        Equal(S(40), c.Remaining(S(500)));
        c.Resume(S(500));
        True(!c.CheckFinished(S(539)));
        True(c.CheckFinished(S(540)));
        True(!c.CheckFinished(S(541)));
        Equal(ClockState.Stopped, c.State);
    }

    public static void Stopwatch_banks_time_across_pauses()
    {
        var c = new StopwatchClock();
        c.Start(S(0)); c.Pause(S(5)); c.Start(S(100));
        Equal(S(7), c.Elapsed(S(102)));
        c.Reset();
        Equal(TimeSpan.Zero, c.Elapsed(S(200)));
    }

    public static void Time_formatting()
    {
        Equal("0:00", TimeText.Format(TimeSpan.Zero));
        Equal("4:05", TimeText.Format(S(245)));
        Equal("1:02:03", TimeText.Format(S(3723)));
        Equal("0:01", TimeText.Format(S(0.2), roundUp: true));
        Equal("0:00", TimeText.Format(S(-5)));
    }

    // ---- settings

    public static void Settings_round_trip()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var store = new SettingsStore(dir);
        store.Save(new Settings { IdleWidth = 150, Style = IslandStyle.Notch, MutedApps = "Teams, Slack" });
        var s = store.Load();
        Equal(150d, s.IdleWidth); Equal(IslandStyle.Notch, s.Style);
        True(s.IsMuted("Microsoft Teams")); True(!s.IsMuted("Mail"));
        Directory.Delete(dir, true);
    }

    public static void Broken_settings_fall_back_and_are_kept()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var store = new SettingsStore(dir);
        File.WriteAllText(store.FilePath, "{ nope");
        Equal(new Settings().IdleWidth, store.Load().IdleWidth);
        True(File.Exists(store.FilePath + ".broken"));
        File.WriteAllText(store.FilePath, """{"idleWidth": 99999, "opacity": -3, "background": "red", "motion": 77}""");
        var s = store.Load();
        Equal(260d, s.IdleWidth); Equal(0.5, s.Opacity); Equal("#000000", s.Background); Equal(MotionFeel.Smooth, s.Motion);
        Directory.Delete(dir, true);
    }

    // ---- position

    public static void Dropped_position_comes_back_where_it_was_left()
    {
        foreach (var (x, y) in new[] { (300d, 500d), (1700d, 90d), (70d, 1036d) })
        {
            var s = new Settings();
            ScreenPlacement.Drop(s, x, y, 1920, 1080);
            var (cx, top) = ScreenPlacement.Locate(s.Normalize(), 1920, 1080);
            True(Math.Abs(cx - x) < 0.5 && Math.Abs(top - y) < 0.5, $"dropped at {x},{y}, came back at {cx},{top}");
        }
    }

    public static void Dropping_near_the_top_docks_and_near_the_middle_centres()
    {
        var s = new Settings();
        ScreenPlacement.Drop(s, 968, 20, 1920, 1080);
        Equal(50d, s.HorizontalPosition);
        Equal(null, s.VerticalPosition);
        Equal((960d, 8d), ScreenPlacement.Locate(s, 1920, 1080));
    }

    public static void Dropping_off_screen_stays_on_screen()
    {
        var s = new Settings();
        ScreenPlacement.Drop(s, -500, 5000, 1920, 1080);
        Equal((8 + s.IdleWidth / 2, 1080 - 8 - s.Height), ScreenPlacement.Locate(s, 1920, 1080));
    }

    public static void Opening_near_an_edge_slides_inwards()
    {
        Equal(0d, ScreenPlacement.Shift(500, 400, 8, 1912));
        Equal(138d, ScreenPlacement.Shift(-130, 400, 8, 1912));
        Equal(-170d, ScreenPlacement.Shift(1036, 206, 8, 1072));
    }

    // ---- colour

    public static void Accent_finds_the_vivid_colour_and_keeps_it_readable()
    {
        byte[] Fill(params (byte R, byte G, byte B, int N)[] c) => [.. c.SelectMany(x => Enumerable.Repeat(new[] { x.B, x.G, x.R, (byte)255 }, x.N).SelectMany(p => p))];
        var red = Palette.Accent(Fill((20, 20, 20, 700), (200, 30, 30, 200), (128, 128, 128, 100)));
        True(red.R > red.G && red.R > red.B, $"not red: {red}");
        var navy = Palette.Accent(Fill((10, 20, 110, 900)));
        True(navy.Luminance >= 0.17, $"too dark on black: {navy}");
        Equal(Palette.Neutral, Palette.Accent(Fill((90, 90, 90, 500))));
        Equal(Palette.Neutral, Palette.Accent([]));
    }

    public static void Hsl_round_trips()
    {
        foreach (var c in new Rgb[] { new(255, 0, 0), new(12, 200, 99), new(1, 2, 3), new(250, 128, 250) })
        {
            var (h, s, l) = c.ToHsl();
            Equal(c, Rgb.FromHsl(h, s, l));
        }
    }

    public static void Full_screen_test_ignores_the_taskbar_gap()
    {
        True(ScreenArea.Covers((0, 0, 1920, 1080), (0, 0, 1920, 1080)));
        True(!ScreenArea.Covers((-8, -8, 1928, 1040), (0, 0, 1920, 1080)));
    }
}
