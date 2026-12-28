using System.Diagnostics;
using Avalonia;

namespace Vintner.Animation;

/// <summary>
/// Every entrance in the app, each designed for its place. The
/// numbers are chosen per case: how far a thing travels says where it comes from, the spring
/// says how heavy it is, the fade is always shorter than the movement so nothing looks ghostly.
/// </summary>
public static class Moves
{
    // ---- Navigation ----

    /// <summary>
    /// A page from the sidebar: rises 22 px, as if the sidebar item below (or above) pushed it
    /// into place; on the glide curve, because pages are large.
    /// </summary>
    public static Entrance PageDown { get; } = new(new GlideCurve(TimeSpan.FromMilliseconds(440)), TimeSpan.FromMilliseconds(200), Y: 22, AsPicture: true);

    /// <summary>Going to a page higher in the sidebar: the same move from above.</summary>
    public static Entrance PageUp { get; } = PageDown.Mirrored;

    /// <summary>
    /// The sidebar's selection handed over to the group below (settings): the drop grows in from
    /// 90 % and 8 px above, just enough to say where it came from, while the old one shrinks away
    /// by the same numbers. Crossing the empty space between the groups would take far too long.
    /// </summary>
    public static Entrance SelectionDown { get; } = new(Springs.Snappy, TimeSpan.FromMilliseconds(120), Y: -8, Scale: 0.9);

    /// <summary>Back to the group above: the same hand-over from below.</summary>
    public static Entrance SelectionUp { get; } = SelectionDown.Mirrored;

    /// <summary>
    /// A game's detail page opening over the library: grows from 98.5 % at the top centre (where
    /// the hero is) while it fades in, like a card being brought forward.
    /// </summary>
    public static Entrance DetailOpen { get; } = new(new SpringCurve(0.46, 0.96), TimeSpan.FromMilliseconds(220),
        Y: 8, Scale: 0.985, Origin: new RelativePoint(0.5, 0, RelativeUnit.Relative));

    /// <summary>Back to the library: the grid settles back from slightly closer (101.2 %), the reverse of opening.</summary>
    public static Entrance LibraryReturn { get; } = new(new SpringCurve(0.40, 1.0), TimeSpan.FromMilliseconds(180),
        Scale: 1.012, Origin: new RelativePoint(0.5, 0, RelativeUnit.Relative));

    /// <summary>
    /// The clicked cover growing into the hero of its page. Everything else on the way in moves on
    /// the same curve, a little later: the library comes closer around the cover and fades, the
    /// page's parts rise into place one after another.
    /// </summary>
    public static GlideCurve CoverOpen { get; } = new(TimeSpan.FromMilliseconds(600));

    /// <summary>The way back is a little quicker: the user is done with the page.</summary>
    public static GlideCurve CoverReturn { get; } = new(TimeSpan.FromMilliseconds(500));

    /// <summary>
    /// A scrolled page (its hero is only a bar) closing: the whole page shrinks into the game's
    /// cover, as an app on a phone goes back into its icon. It has further to shrink than a hero.
    /// </summary>
    public static GlideCurve PageReturn { get; } = new(TimeSpan.FromMilliseconds(540));

    /// <summary>The corners of that page as soon as it is a card.</summary>
    public const double PageCorner = 22;

    /// <summary>The library seen past a cover that has been opened: this much closer, as if walking up to it.</summary>
    public const double LibraryCloser = 1.06;

    /// <summary>The rest of the library fading under a cover that has been opened.</summary>
    public static TimeSpan LibraryLeave { get; } = TimeSpan.FromMilliseconds(170);

    /// <summary>The first part of the page to follow the cover, and the time to the next one.</summary>
    public static TimeSpan FollowDelay { get; } = TimeSpan.FromMilliseconds(110);

    public static TimeSpan FollowStagger { get; } = TimeSpan.FromMilliseconds(40);

    /// <summary>A part of the page rises this far, in this time.</summary>
    public const double FollowRise = 36;

    public static GlideCurve Follow { get; } = new(TimeSpan.FromMilliseconds(480));

    /// <summary>The page's parts leaving on the way back: quickly, sinking a little.</summary>
    public static TimeSpan FollowLeave { get; } = TimeSpan.FromMilliseconds(120);

    public const double FollowSink = 14;

    /// <summary>Tab content (detail, runtime, Steam sections): slides 18 px in the direction of the tab, a quick, light spring.</summary>
    public static Entrance TabForward { get; } = new(new SpringCurve(0.34, 0.92), TimeSpan.FromMilliseconds(160), X: 18);

    public static Entrance TabBack { get; } = TabForward.Mirrored;

    /// <summary>A settings category: the list is vertical, so the content moves 10 px vertically, shorter than a page.</summary>
    public static Entrance CategoryDown { get; } = new(new SpringCurve(0.32, 1.0), TimeSpan.FromMilliseconds(150), Y: 10);

    public static Entrance CategoryUp { get; } = CategoryDown.Mirrored;

    /// <summary>A wizard step: travels further (28 px) and a touch springier, like turning a page of a booklet.</summary>
    public static Entrance StepForward { get; } = new(new SpringCurve(0.44, 0.88), TimeSpan.FromMilliseconds(200), X: 28);

    public static Entrance StepBack { get; } = StepForward.Mirrored;

    // ---- Content ----

    /// <summary>
    /// Cover cards after a filter or search: each rises 12 px from 96 % with a soft bounce, one
    /// after another (see <see cref="CardStagger"/>), so the grid "deals" itself in reading order.
    /// </summary>
    public static Entrance CardDeal { get; } = new(new SpringCurve(0.48, 0.82), TimeSpan.FromMilliseconds(220), Y: 12, Scale: 0.96);

    /// <summary>Between two dealt cards.</summary>
    public static TimeSpan CardStagger { get; } = TimeSpan.FromMilliseconds(22);

    /// <summary>List rows after a filter: a shorter, flatter deal (6 px, no scale) for dense rows.</summary>
    public static Entrance RowDeal { get; } = new(new SpringCurve(0.36, 1.0), TimeSpan.FromMilliseconds(160), Y: 6);

    public static TimeSpan RowStagger { get; } = TimeSpan.FromMilliseconds(14);

    /// <summary>An empty state's icon: floats up and pops from 80 % with a visible bounce, drawing the eye.</summary>
    public static Entrance EmptyIcon { get; } = new(new SpringCurve(0.55, 0.62), TimeSpan.FromMilliseconds(200), Y: 10, Scale: 0.8);

    /// <summary>An empty state's text, after its icon.</summary>
    public static Entrance EmptyText { get; } = new(new SpringCurve(0.40, 1.0), TimeSpan.FromMilliseconds(200), Y: 8);

    /// <summary>Between the empty state's badge, its text and its actions.</summary>
    public static TimeSpan EmptyTextDelay { get; } = TimeSpan.FromMilliseconds(70);

    /// <summary>Entries closing the gap one of them left: from where they were, plainly, without a fade or a bounce.</summary>
    public static Entrance CloseUp { get; } = new(new SpringCurve(0.36, 1.0), TimeSpan.FromMilliseconds(1), Opacity: 1);

    /// <summary>
    /// The sidebar unfolding or folding, and the library's covers going to where they fit beside it:
    /// one curve for both, or the covers would drift against the edge they follow.
    /// </summary>
    public static GlideCurve Sidebar { get; } = new(TimeSpan.FromMilliseconds(440));

    public static TimeSpan SidebarDuration => Sidebar.Duration;

    /// <summary>A cover staying in its row while the number of columns changes: from its old place and size (set where it is played).</summary>
    public static Entrance Reflow { get; } = new(Sidebar, TimeSpan.FromMilliseconds(1), Opacity: 1, Origin: RelativePoint.TopLeft);

    /// <summary>A cover that goes to another row comes in at its end, instead of crossing the whole page.</summary>
    public static Entrance ReflowRow { get; } = new(Sidebar, TimeSpan.FromMilliseconds(260), Origin: RelativePoint.TopLeft);

    /// <summary>A new task in the task panel: drops in from 8 px above, where new things appear.</summary>
    public static Entrance TaskRow { get; } = new(new SpringCurve(0.38, 0.9), TimeSpan.FromMilliseconds(180), Y: -8);

    /// <summary>The Steam import bar: rises 28 px from the bottom edge with a bounce, like an iOS toolbar.</summary>
    public static Entrance ActionBar { get; } = new(new SpringCurve(0.50, 0.74), TimeSpan.FromMilliseconds(180), Y: 28, Scale: 0.96,
        Origin: new RelativePoint(0.5, 1, RelativeUnit.Relative));

    /// <summary>The launch button changing state: the new pill swells from 92 % with a bounce; the morph is the feedback.</summary>
    public static Entrance LaunchMorph { get; } = new(new SpringCurve(0.46, 0.68), TimeSpan.FromMilliseconds(140), Scale: 0.92,
        Origin: new RelativePoint(1, 0.5, RelativeUnit.Relative));

    /// <summary>The favorite heart: pops from nothing with a big overshoot and a small turn, like a "like".</summary>
    public static Entrance HeartPop { get; } = new(new SpringCurve(0.42, 0.5), TimeSpan.FromMilliseconds(120), Scale: 0.2, Rotate: -18);

    /// <summary>Badges on the cover (running, preparing): pop from 70 % at their corner.</summary>
    public static Entrance BadgePop { get; } = new(new SpringCurve(0.40, 0.66), TimeSpan.FromMilliseconds(140), Scale: 0.7,
        Origin: new RelativePoint(0, 0, RelativeUnit.Relative));

    /// <summary>An expanded section's content: slides down 6 px from under its header.</summary>
    public static Entrance Disclose { get; } = new(new SpringCurve(0.34, 1.0), TimeSpan.FromMilliseconds(160), Y: -6);

    /// <summary>The detail hero's artwork: settles from 106 % over a long, decelerating spring (a slow "Ken Burns").</summary>
    public static Entrance HeroSettle { get; } = new(new SpringCurve(1.1, 1.0), TimeSpan.FromMilliseconds(260), Scale: 1.06);

    /// <summary>The hero's logo or title: rises 12 px a beat after the artwork starts settling.</summary>
    public static Entrance HeroTitle { get; } = new(new SpringCurve(0.50, 0.9), TimeSpan.FromMilliseconds(240), Y: 12);

    /// <summary>How long the hero title waits for the artwork.</summary>
    public static TimeSpan HeroTitleDelay { get; } = TimeSpan.FromMilliseconds(90);

    /// <summary>The hero folding to a bar when another tab is chosen, and opening again on the overview: large, so no bounce.</summary>
    public static GlideCurve HeroFold { get; } = new(TimeSpan.FromMilliseconds(480));

    // ---- Bars ----

    /// <summary>A floating bar taking its new width when its content switches: a quick stretch with a little give.</summary>
    public static SpringCurve BarMorph { get; } = new(0.36, 0.82);

    public static TimeSpan BarMorphDuration => BarMorph.Duration;

    // ---- Controls ----

    /// <summary>The toggle's knob: flicked across quickly, overshooting only just (about 1.5 %).</summary>
    public static SpringCurve ToggleKnob { get; } = new(0.26, 0.8);

    public static TimeSpan ToggleKnobDuration => ToggleKnob.Duration;

    /// <summary>The knob stretching under the pointer and back.</summary>
    public static SpringCurve ToggleStretch { get; } = new(0.20, 0.9);

    public static TimeSpan ToggleStretchDuration => ToggleStretch.Duration;

    // ---- Charts (driven by ChartControl.Growth, linear time eased per mark) ----

    /// <summary>Columns rise from the baseline with a small bounce (about 3 % overshoot)...</summary>
    public static SpringCurve ColumnGrow { get; } = new(0.50, 0.78);

    /// <summary>...one after another: the last column starts 45 % into the entrance, a left-to-right sweep.</summary>
    public const double ColumnsSpread = 0.45;

    public static TimeSpan ColumnsDuration { get; } = TimeSpan.FromMilliseconds(760);

    /// <summary>Share capsules (ranking, segmented bars) extend from the left and settle without bouncing.</summary>
    public static SpringCurve ShareGrow { get; } = new(0.55, 0.92);

    public static TimeSpan ShareDuration { get; } = TimeSpan.FromMilliseconds(640);

    /// <summary>The trend line is drawn left to right (ease in-out, like a pen) and its end marker pops when it arrives.</summary>
    public static TimeSpan LineDuration { get; } = TimeSpan.FromMilliseconds(700);

    public static SpringCurve MarkerPop { get; } = new(0.30, 0.55);

    /// <summary>
    /// How long after their page was opened charts and figures begin: when it has all but arrived.
    /// Moving at the same time they would have the whole page redrawn while it glides.
    /// </summary>
    public static TimeSpan FiguresWait { get; } = TimeSpan.FromMilliseconds(260);

    /// <summary>What is left of <see cref="FiguresWait"/> for something loaded at <paramref name="loaded"/> (a <see cref="Stopwatch"/> timestamp).</summary>
    public static TimeSpan FiguresDelay(long loaded)
    {
        var left = FiguresWait - Stopwatch.GetElapsedTime(loaded);
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    /// <summary>Heat cells ripple in column by column across 55 % of the entrance, each popping with a bounce.</summary>
    public const double HeatSpread = 0.55;

    public static SpringCurve HeatCellPop { get; } = new(0.34, 0.66);

    public static TimeSpan HeatDuration { get; } = TimeSpan.FromMilliseconds(680);

    /// <summary>A headline figure counting to its value, quickly at first, slowing as it arrives (quintic ease-out).</summary>
    public static TimeSpan CountDuration { get; } = TimeSpan.FromMilliseconds(720);

    // ---- Popups ----

    /// <summary>A select's list: unfolds downward from its top edge, quick and without bounce.</summary>
    public static Entrance DropDown { get; } = new(new SpringCurve(0.30, 1.0), TimeSpan.FromMilliseconds(120), Y: -6, Scale: 0.96,
        Origin: new RelativePoint(0.5, 0, RelativeUnit.Relative));

    /// <summary>A menu: grows from the corner it is anchored to with a slight spring.</summary>
    public static Entrance Menu { get; } = new(new SpringCurve(0.30, 0.86), TimeSpan.FromMilliseconds(110), Scale: 0.92);

    /// <summary>A flyout panel (tasks): larger, so it grows less (96 %) and drops 6 px.</summary>
    public static Entrance Flyout { get; } = new(new SpringCurve(0.36, 0.9), TimeSpan.FromMilliseconds(140), Y: -6, Scale: 0.96);

    /// <summary>A tooltip: only rises 4 px while fading; tooltips should never draw attention.</summary>
    public static Entrance Tooltip { get; } = new(new SpringCurve(0.25, 1.0), TimeSpan.FromMilliseconds(110), Y: 4);

    /// <summary>A closed popup of any kind: its picture fades, without moving.</summary>
    public static TimeSpan PopupLeave { get; } = TimeSpan.FromMilliseconds(110);
}
