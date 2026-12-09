using System;
using System.Collections.Generic;
using System.Linq;

namespace Bootman.Domain
{
    public sealed class ShopRow
    {
        public ShopItem Item; public bool Owned, CanBuy; public string Reason; // null, owned, level, collections, lot, prerequisite, daily-limit, credits
        public long NextAt;            // wall-clock ms when the energy drink can be bought again (daily-limit only)
        public int EnergyLeftToday;    // boost item only
    }

    public sealed class AlexView
    {
        public bool Unlocked, Hired, CanHire, CanAsk, ReportOpen; public int HireCost, Debt;
        public AlexStock Boots; public AlexPending Pending; public AlexHelp Help; public AlexResult LastResult;
        public string Coaching, CoachingText, CoachingNote, ExcuseLine, ExcuseReply;
        public bool WaitingForAnswer, CanCollect; public int PaidCollections, FreeRemovals, Discounts, CommissionTotal;
    }

    /// <summary>
    /// The one place screens call to change the game (shop, equipment, Alex, rival, community, daily tally).
    /// Engine-free: PatrolDirector owns an instance (director.Commands). Each command runs the rule, saves on success
    /// and raises Changed, so a screen only has to call a method and redraw from the returned view models.
    /// Commands never bypass the rules: a refused command changes nothing and says why.
    /// </summary>
    public sealed class PatrolCommands
    {
        readonly Func<GameState> _state; readonly IRandom _rng; readonly Action _save; readonly Func<long> _nowMs; readonly Func<string> _dayKey;
        int _sequence;
        public event Action Changed;

        public PatrolCommands(Func<GameState> state, IRandom rng, Action save, Func<long> nowMs, Func<string> dayKey)
        { _state = state; _rng = rng; _save = save ?? (() => { }); _nowMs = nowMs ?? (() => 0L); _dayKey = dayKey ?? (() => null); }

        GameState S => _state();
        string Op(string kind, string given) => given ?? $"{kind}-{S.Revision}-{_sequence++}";
        bool Done(bool ok) { if (ok) { _save(); Changed?.Invoke(); } return ok; }

        // ------------------------------------------------------------------ shop

        public int Credits => S.Credits;
        public int Level => S.Level;
        public ProgressionInfo Progression => ShopRules.Progression(S);

        /// <summary>Every shop item with whether it can be bought right now and, if not, why.</summary>
        public List<ShopRow> ShopRows(string area = FrontLot.AreaId)
        {
            var s = S; var rows = new List<ShopRow>();
            foreach (var item in ShopRules.Items)
            {
                var row = new ShopRow { Item = item, Owned = item.Kind != "boost" && ShopRules.Owns(s, item.Id, area) };
                if (item.Kind == "boost") { var e = ShopRules.EnergyAvailable(s, _nowMs()); row.EnergyLeftToday = e.Remaining; row.NextAt = e.NextAt; }
                row.Reason = row.Owned ? "owned" : s.Level < item.MinLevel ? "level"
                    : item.MinCollections > 0 && s.Paid < item.MinCollections && !ShopRules.LotUnlocked(s, item.Id) ? "collections"
                    : item.Kind == "scenery" && !ShopRules.LotUnlocked(s, area) ? "lot"
                    : item.Requires != null && !ShopRules.LotUnlocked(s, item.Requires) ? "prerequisite"
                    : item.Kind == "boost" && row.EnergyLeftToday == 0 ? "daily-limit" : s.Credits < item.Price ? "credits" : null;
                row.CanBuy = row.Reason == null; rows.Add(row);
            }
            return rows;
        }

        public ShopResult Buy(string itemId, string area = FrontLot.AreaId, string operationId = null)
        { var r = ShopRules.Purchase(S, itemId, _nowMs(), area, Op("buy-" + itemId, operationId)); Done(r.Ok); return r; }

        public bool WearUniform(string colour) => Done(ShopRules.EquipUniform(S, colour));
        public bool SetDecal(bool on, string colour = null) => Done(ShopRules.EquipDecal(S, on, colour));
        public bool LotUnlocked(string area) => ShopRules.LotUnlocked(S, area);
        public bool EnergyIntroAvailable => ShopRules.EnergyIntroAvailable(S);
        public bool OpenEnergyIntro() => Done(ShopRules.OpenEnergyIntro(S));
        public bool AnswerEnergyIntro(bool buy) => Done(ShopRules.ResolveEnergyIntro(S, buy, _nowMs()));
        public bool AnnounceLevelTwo() => Done(ShopRules.AnnounceLevelTwo(S));

        // ------------------------------------------------------------------ lots

        public string Area => S.Area;
        /// <summary>The four core lots with whether Bootman can drive there now. Only lots with a built scene should be offered.</summary>
        public List<(AreaDef area, bool unlocked, bool here)> LotRows() => Areas.Core.Select(a => (a, ShopRules.LotUnlocked(S, a.Id), a.Id == S.Area)).ToList();
        /// <summary>Drives to another unlocked lot. Cars that left while Bootman was away are replaced by new arrivals.</summary>
        public VisitResult VisitLot(string area) { var r = PatrolEngine.VisitLot(S, area, _rng); Done(r.Changed); return r; }

        // ------------------------------------------------------------------ equipment

        /// <summary>Status of every item this owner ("bootman" or "alex") can have, in catalogue order.</summary>
        public List<EquipmentStatus> EquipmentRows(string owner = EquipmentRules.Bootman)
        {
            var rows = new List<EquipmentStatus>(); long now = _nowMs();
            foreach (var item in EquipmentRules.Items) { var st = EquipmentRules.Status(S, owner, item.Id, now); if (st != null) rows.Add(st); }
            return rows;
        }

        public EquipmentResult BuyEquipment(string owner, string itemId, string operationId = null)
        { var r = EquipmentRules.Purchase(S, owner, itemId, _nowMs(), Op("equip-" + itemId, operationId)); Done(r.Ok); return r; }

        public EquipmentResult UpgradeEquipment(string owner, string itemId, string operationId = null)
        { var r = EquipmentRules.StartUpgrade(S, owner, itemId, _nowMs(), Op("upgrade-" + itemId, operationId)); Done(r.Ok); return r; }

        /// <summary>Call about once a second while playing and when a screen opens: finishes upgrades whose wait has passed.</summary>
        public List<CompletedUpgrade> FinishUpgrades() { var done = EquipmentRules.FinishUpgrades(S, _nowMs()); Done(done.Count > 0); return done; }

        public EquipmentEffects Effects => EquipmentRules.Effects(S);

        // ------------------------------------------------------------------ Alex

        // Coaching card text, verbatim from rookie-ui.js: { what Alex says, the note under it }.
        static readonly Dictionary<string, string[]> CoachingLines = new Dictionary<string, string[]>
        {
            { "declined", new[] { "Okay, Boss. I will leave this one for you.", "You can inspect and handle it yourself during patrol." } },
            { "correct-no", new[] { "Got it. Valid parking means no boot.", "Good call. Leave authorized vehicles alone." } },
            { "unverified", new[] { "We could not verify it. I will leave it alone, Boss.", "An unavailable lookup is not evidence of a violation." } },
            { "wrong-yes", new[] { "Hang on, Boss. We do not have a verified violation here.", "No boots were installed. Check the evidence and leave this car." } },
            { "stale", new[] { "Someone already handled this one. I will find another car.", "No duplicate installation or collection was made." } },
            { "handoff", new[] { "Boss, this one needs your experience. Can you take over?", "Handle this incident during patrol. No rookie payment or discount was made." } },
        };

        public AlexView Alex
        {
            get
            {
                var s = S; var r = s.Rookie; var p = r.Pending; var job = p.Present ? s.Job(p.SlotId) : null;
                var excuse = r.LastResult.Present && r.LastResult.ExcuseIndex >= 0 ? Bootman.Domain.Alex.Excuses[r.LastResult.ExcuseIndex] : null;
                return new AlexView
                {
                    Unlocked = Bootman.Domain.Alex.Unlocked(s), Hired = r.Hired, HireCost = s.FastPass.Active ? 0 : Bootman.Domain.Alex.HiringCost, Debt = Bootman.Domain.Alex.Debt(s),
                    CanHire = Bootman.Domain.Alex.Unlocked(s) && !r.Hired && s.Credits >= 0 && r.InvestCost == 0,
                    CanAsk = r.Hired && !p.Present && !r.ReportOpen && s.JobsIn().Any(j => j.Status == JobStatus.Parked && !r.Seen.Contains(j.SlotId + ":" + j.Vehicle.Serial)),
                    Boots = Bootman.Domain.Alex.BootStock(s), Pending = p, Help = r.Help, LastResult = r.LastResult, ReportOpen = r.ReportOpen,
                    Coaching = r.Coaching, CoachingText = !string.IsNullOrEmpty(r.Coaching) && CoachingLines.TryGetValue(r.Coaching, out var line) ? line[0] : null,
                    CoachingNote = !string.IsNullOrEmpty(r.Coaching) && CoachingLines.TryGetValue(r.Coaching, out var note) ? note[1] : null,
                    ExcuseLine = excuse?.Line, ExcuseReply = excuse?.Reply,
                    WaitingForAnswer = p.Present && p.Stage == AlexStage.Question,
                    CanCollect = p.Present && p.Stage == AlexStage.Waiting && !r.Help.Present && job != null && job.Status == JobStatus.Booted && job.Wait <= 0 && job.Customer.Present,
                    PaidCollections = r.PaidCollections, FreeRemovals = r.FreeRemovals, Discounts = r.Discounts, CommissionTotal = r.CommissionTotal,
                };
            }
        }

        public bool HireAlex(string operationId = null) => Done(Bootman.Domain.Alex.Hire(S, Op("hire-alex", operationId)));
        public bool AnnounceLevelThree() => Done(Bootman.Domain.Alex.AnnounceLevelThree(S));
        /// <summary>Alex inspects a car (the given slot, or his own pick) and asks whether to boot it.</summary>
        public AlexAnswer AlexAsk(string slotId = null) { var a = Bootman.Domain.Alex.Ask(S, slotId); Done(a.Ok); return a; }
        public AlexAnswer AlexAnswer(bool yes, string operationId = null) { var a = Bootman.Domain.Alex.Answer(S, yes, Op("alex-answer", operationId), _dayKey()); Done(a.Ok || a.Reason == "stale"); return a; }
        /// <summary>Alex takes the payment, or reports that he needs Bootman (NeedsHelp) or lost the job to the rival (Handoff).</summary>
        public AlexAnswer AlexCollect(string operationId = null) { var a = Bootman.Domain.Alex.Collect(S, _rng, Op("alex-collect", operationId)); Done(a.Ok); return a; }
        public bool AlexAcknowledgeHelp() => Done(Bootman.Domain.Alex.AcknowledgeHelp(S));
        public bool AlexFinishHelp() => Done(Bootman.Domain.Alex.FinishHelp(S));
        // Alex patrolling a lot on his own. Call AlexPatrolStep every frame with scaled game time once he is assigned.
        public string AlexLot => S.Rookie.AssignedLot;
        public AlexAutopilot AlexWork => S.Rookie.Autopilot;
        public bool AlexOwesExplanation => S.Rookie.ExplanationPending;
        public AlexAssignResult AlexAssign(string area) { var a = AlexPatrol.Assign(S, area); Done(a.Ok && !a.Unchanged); return a; }
        public AlexAssignResult AlexStartPatrol() { var a = AlexPatrol.Start(S, _dayKey()); Done(a.Ok && !a.Unchanged); return a; }
        public AlexAssignResult AlexStopPatrol() { var a = AlexPatrol.Stop(S); Done(a.Ok); return a; }
        public bool AlexHearExplanation() => Done(AlexPatrol.AcknowledgeExplanation(S));
        /// <summary>Advances Alex's own patrol. Saves only when something happened (an event), not every frame.</summary>
        public List<AlexPatrolEvent> AlexPatrolStep(float deltaSeconds, IEnumerable<string> blockedIds = null)
        { var events = AlexPatrol.Tick(S, deltaSeconds, _rng, _dayKey(), blockedIds); Done(events.Count > 0); return events; }
        public bool AlexCloseReport() => Done(Bootman.Domain.Alex.AcknowledgeReport(S));

        // ------------------------------------------------------------------ rival

        public RivalEvent RivalEvent => Rival.Current(S);
        public bool RivalActive { get { var e = Rival.Current(S); return e != null && !string.IsNullOrEmpty(e.TargetSlot); } }

        /// <summary>
        /// Drives the rival scene by game time. Call every frame with scaled delta time while a visit is queued.
        /// Picks her target when a customer is waiting, advances through the stages and finishes the visit.
        /// Returns the frame to draw, or null when there is nothing to show (no visit, or nobody waiting yet).
        /// </summary>
        public RivalFrame? RivalStep(float deltaSeconds)
        {
            var s = S; var e = Rival.Current(s); if (e == null) return null;
            if (string.IsNullOrEmpty(e.TargetSlot)) { e = Rival.AssignTarget(s); if (string.IsNullOrEmpty(e.TargetSlot)) return null; Done(true); }
            float dt = float.IsNaN(deltaSeconds) || float.IsInfinity(deltaSeconds) ? 0 : Math.Max(0, deltaSeconds);
            Rival.Update(s, e.Stage, e.Elapsed + dt);
            var frame = Rival.Frame(e.Stage, e.Elapsed);
            if (!frame.StageComplete) return frame;
            var next = Rival.NextStage(e.Stage);
            if (next != null) { Rival.Update(s, next, 0); Done(true); return Rival.Frame(next, 0); }
            Done(Rival.Finish(s)); return frame;
        }

        /// <summary>The "continue" button during her minute of crying: skips to the next stage.</summary>
        public bool RivalContinue()
        {
            var e = Rival.Current(S); if (e == null || !Rival.Frame(e.Stage, e.Elapsed).CanContinue) return false;
            return Done(Rival.Update(S, Rival.NextStage(e.Stage), 0));
        }

        // ------------------------------------------------------------------ community

        /// <summary>First-pass scene timing (seconds). "asking" lasts until the player answers.</summary>
        public const float CommunityApproachSeconds = 3f, CommunityBlessingSeconds = 3f, CommunityLeaveSeconds = 3f;

        public CommunityRequest CommunityRequest => Community.Current(S);

        /// <summary>Drives the donation request by game time. Returns the request to draw, or null when nobody is asking.
        /// The scene stops at "asking" until Donate is called.</summary>
        public CommunityRequest CommunityStep(float deltaSeconds)
        {
            var s = S; var r = Community.Current(s); if (r == null) return null;
            if (r.Stage == "pending") { Community.Begin(s); Done(true); return r; }
            if (r.Area != s.Area) return null; // the scene waits in the lot where it started
            float dt = float.IsNaN(deltaSeconds) || float.IsInfinity(deltaSeconds) ? 0 : Math.Max(0, deltaSeconds);
            Community.Update(s, r.Stage, r.Elapsed + dt);
            if (r.Stage == "approach" && r.Elapsed >= CommunityApproachSeconds) Done(Community.Update(s, "asking", 0));
            else if (r.Stage == "blessing" && r.Elapsed >= CommunityBlessingSeconds) Done(Community.Update(s, "leave", 0));
            else if (r.Stage == "leave" && r.Elapsed >= CommunityLeaveSeconds) { Done(Community.Finish(s)); return null; }
            return r;
        }

        /// <summary>The paid helper's visit in the Rear lot (he points out two violations), or null. Presentation reports
        /// stages with GuideUpdate and ends it with GuideFinish.</summary>
        public CommunityHelper GuideBegin() { long rev = S.Revision; var h = Community.BeginGuide(S); Done(S.Revision != rev); return h; }
        public bool GuideUpdate(int id, string stage, float elapsed) => Done(Community.UpdateGuide(S, id, stage, elapsed));
        public bool GuideFinish(int id) => Done(Community.FinishGuide(S, id));

        // ------------------------------------------------------------------ campfire secret and Brian's limo

        public SecretState SecretView => S.Secret;
        /// <summary>The player tapped the campsite (Rear lot only).</summary>
        public SecretTap SecretTap() { var t = Secret.Tap(S); Done(t.Accepted); return t; }
        /// <summary>Starts or resumes the secret scene due in the Rear lot; pass the selected car so Brian can walk up to his booted limo.</summary>
        public SecretScene SecretBegin(string selectedId = null) { long rev = S.Revision; var e = Secret.Begin(S, selectedId); Done(S.Revision != rev); return e; }
        /// <summary>Drives the scene by scaled game time (10 s a step). Saves when the step changes or coins are paid.</summary>
        public SecretScene SecretStep(float deltaSeconds)
        { var s = S; string before = s.Secret.Scene.Stage; int credits = s.Credits; bool was = s.Secret.Scene.Present; var e = Secret.Advance(s, deltaSeconds); Done(was && (e == null || e.Stage != before || s.Credits != credits)); return e; }
        public SecretStep SecretStepInfo { get { var e = S.Secret.Scene; return e.Present ? Array.Find(Secret.Scenes[e.Kind], p => p.Id == e.Stage) : null; } }
        public bool SecretCanChoose => Secret.CanChoose(S) ;
        public bool SecretDonate(bool yes, string operationId = null) => Done(Secret.ChooseDonation(S, yes, Op("secret-donate", operationId)));

        // ------------------------------------------------------------------ lucky break, scratch tickets, the cat

        public LuckyAvailability LuckyReady => LuckyBreak.Available(S, _nowMs());
        /// <summary>Spins the free wheel (one spin a minute). Sector is the index into LuckyBreak.Sectors to land on.</summary>
        public LuckyResult LuckySpin(string operationId = null) { var r = LuckyBreak.Spin(S, _nowMs(), _rng, Op("lucky", operationId)); Done(r.Ok || r.Reason == "cooldown"); return r; }
        public ScratchTicket ScratchTicket => S.Scratch.Active;
        public int ScratchWaiting => ScratchTickets.Waiting(S);
        // No buy hook: Chris decided on 2026-12-09 that scratch tickets are found on the ground only, never sold.
        /// <summary>Foil cells scratched this frame (index = row * 32 + column). Saves when the ticket is revealed, not per stroke.</summary>
        public ScratchResult ScratchCells(IEnumerable<int> cells) { var r = ScratchTickets.Scratch(S, cells); if (r.NewlyRevealed) Done(true); else if (r.Changed) Changed?.Invoke(); return r; }
        public ScratchResult ScratchRevealAll() { var r = ScratchTickets.Reveal(S); Done(r.Ok); return r; }
        public ScratchResult ScratchOpenNext() { var r = ScratchTickets.OpenNext(S); Done(r.Ok); return r; }
        /// <summary>Tickets lying on the ground in the current lot, and picking one up.</summary>
        public List<TicketDrop> TicketsOnGround => TicketDrops.In(S);
        public ScratchResult TicketPickup(int dropId, string operationId = null) { var r = ScratchTickets.Pickup(S, dropId, _rng, Op("ticket-pickup", operationId)); Done(r.Ok); return r; }
        /// <summary>Holiday costume pieces won from found tickets: what is owned and what is marked as worn.
        /// HolidayWear toggles one owned piece ("hat", "shoes", "shirt", "pants"), or "full" / "none".</summary>
        public HolidayWardrobe Wardrobe => S.Shop.Holiday;
        public bool HolidayWear(string id) => Done(Holiday.Equip(S, id));
        /// <summary>The cat's reaction to being tapped: "friendly", "feisty" or "shy". Timings are in Cat.Stages.</summary>
        public string CatReaction() => Cat.Choose(_rng);

        // ------------------------------------------------------------------ planter cleanup

        /// <summary>Call when the detouring (every tenth) driver kicks a planter. True when a cleanup was scheduled.</summary>
        public bool KickPlanter(string carId, string planterId) { long rev = S.Revision; bool scheduled = Maintenance.RecordKick(S, carId, planterId); Done(S.Revision != rev); return scheduled; }
        /// <summary>Planters to draw knocked over (stage "mess" or mid-cleanup) or signed, for a lot.</summary>
        public List<PlanterEvent> Planters(string area = null) => S.Maintenance.Items.Where(e => e.Area == (area ?? S.Area)).ToList();
        /// <summary>The caretaker's cleanup to play in this lot now, or null.</summary>
        public PlanterEvent CleanupBegin() { long rev = S.Revision; var e = Maintenance.Begin(S); Done(S.Revision != rev); return e; }
        public bool CleanupUpdate(int id, string stage, float elapsed) => Done(Maintenance.Update(S, id, stage, elapsed));
        public bool CleanupFinish(int id) => Done(Maintenance.Finish(S, id));

        public bool CanDonate { get { var r = Community.Current(S); return r != null && r.Stage == "asking" && S.Credits >= Community.Donation; } }
        public bool Donate(bool yes, string operationId = null) => Done(Community.ChooseDonation(S, yes, Op("donate", operationId)));
        public int DonatedTotal => S.Community.Donated;

        // ------------------------------------------------------------------ daily tally and stats

        public int BootedToday => DailyBoots.Booted(S, _dayKey());
        public int BootedAllTime => Community.TotalBooted(S);
        public List<DayCount> BootedByDay => S.DailyBoots.ToList();
        public PatrolStats Stats => PatrolEngine.Stats(S);
    }
}
