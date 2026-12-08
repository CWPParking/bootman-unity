// AUTO-GENERATED from reference-web/dist/dialogue.js by tools/gen-dialogue.mjs. Do not paraphrase; regenerate instead.
namespace Bootman.Domain
{
    public sealed class Quip
    {
        public readonly string Line; public readonly string Reply; public readonly string[] Violations;
        public Quip(string line, string reply, string[] violations) { Line = line; Reply = reply; Violations = violations; }
        public bool Matches(string caseId) { if (Violations == null) return true; foreach (var v in Violations) if (v == caseId) return true; return false; }
    }

    public static class Dialogue
    {
        public const int WaitingRemarkAfter = 60;
        public static readonly Quip[] DriverQuips = {
            new Quip("I do this all the time!", "Then this is your frequent-parker plot twist.", null),
            new Quip("You shouldn't charge me on my birthday!", "Happy birthday! The parking meter didn’t get the invite.", null),
            new Quip("My hazard lights are basically a parking permit!", "Blinking is a lighting package, not a permit.", new[]{"reservedMissing", "accessMissing", "accessExpired"}),
            new Quip("I was only gone for one tiny coffee… and a sandwich.", "The sandwich must have filed an extension.", null),
            new Quip("I thought 'reserved' meant someone saved it for me!", "They did. They’re still waiting for their own car.", new[]{"reservedMissing"}),
            new Quip("I parked across two spaces because I’m saving room for the person I’m becoming.", "Hopefully that person can park.", new[]{"double"}),
            new Quip("Can I pay you in five-star reviews?", "My wheel locks have terrible taste in reviews.", null),
        };
        public static readonly Quip[] PatientQuips = {
            new Quip("I could’ve bought myself new shoes. Somehow, my car got the footwear instead.", null, null),
            new Quip("That was my steak dinner money. Guess tonight’s special is humble pie.", null, null),
            new Quip("I could’ve bought concert tickets. At least this came with a live performance.", null, null),
            new Quip("I could’ve bought binoculars. In hindsight, those might’ve helped me spot the sign.", null, null),
            new Quip("I saved thirty seconds of walking and bought myself an afternoon of standing.", null, null),
            new Quip("Can we play Rock, Paper, Scissors? And if I win you take the boots off for free?", "Nice try! It’s still 7.5 credits for the two boots.", null),
            new Quip("Good news: I finally found somewhere my car can stay committed.", null, null),
            new Quip("I came for a latte. The car ordered two lemon accessories.", null, null),
            new Quip("Does this make my car part of the neighborhood watch?", null, null),
            new Quip("I asked for curbside pickup. Apparently that includes my wheels.", null, null),
            new Quip("At least somebody remembered to lock my car.", null, null),
            new Quip("Can you put these on the other side? I’m trying to get my good angle.", null, null),
            new Quip("My car has more matching accessories than I do.", null, null),
            new Quip("I told my friends I was getting my wheels done. Technically true.", null, null),
            new Quip("I was planning to leave. My wheels voted against it.", null, null),
            new Quip("This is the least relaxing café loyalty program I’ve ever joined.", null, null),
            new Quip("Do the boots come in my car’s color, or is yellow mandatory?", null, null),
            new Quip("I wanted an iced coffee, not a grounded vehicle.", null, null),
        };
        public static readonly Quip[] WaitingQuips = {
            new Quip("I’ve been here so long, the café offered me a job.", "Let’s get you out before they put you on the schedule.", null),
            new Quip("What took you so long? Did you forget how to tie your shoes or something?", "Laces secured. Boots coming off.", null),
            new Quip("Where have you been? I've been waiting since last Christmas!", "Good news: your wait won’t make it to New Year’s.", null),
            new Quip("I literally fell asleep in my car waiting for you!", "Wake-up service included. Let’s get these off.", null),
            new Quip("Did you stop to handcraft the key?", "Nope. Standard key, dramatic entrance.", null),
            new Quip("I asked for a boot removal, not a long-term relationship with this parking space!", "Good news: I’m here to break you two up.", null),
            new Quip("Did you stop for coffee, or grow the beans yourself?", "Just picked up the key. No farming involved.", null),
            new Quip("I was starting to think the boot removal guy got booted.", "No, but my schedule did.", null),
            new Quip("I’ve aged so much, my license photo doesn’t match anymore!", "Then let’s get you moving before the next photo.", null),
            new Quip("My phone died, recharged, and died again waiting for you!", "Good thing this key doesn’t need a charger.", null),
            new Quip("Next time, should I book an appointment or an entire vacation?", "Let’s get this trip back on schedule.", null),
        };
    }
}
