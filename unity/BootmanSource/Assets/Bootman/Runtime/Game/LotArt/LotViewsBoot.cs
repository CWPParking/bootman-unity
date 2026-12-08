using Bootman.Domain;
using UnityEngine;

namespace Bootman.Game.LotArt
{
    /// <summary>Registers the Courtyard, Rear and Market lot views and their navigation. A lot is only switched over when
    /// the rules' slot coordinates match its plan; until then the integration placeholder stays, so cars never sit off
    /// their painted bays.</summary>
    public static class LotViewsBoot
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
            foreach (var area in LotPlans.Areas)
            {
                var plan = LotPlans.For(area);
                if (!LotPlanRules.MatchesRules(plan)) { Debug.Log($"[Bootman] {area}: lot view waiting for matching slot coordinates; placeholder in use."); continue; }
                LotGeometry.Register(new PlanLotGeometry(plan));
                string a = area;
                LotScenes.Register(a, (parent, geo) => LotSceneView.Build(parent, a));
            }
        }
    }
}
