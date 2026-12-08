using System;
using System.Collections.Generic;

namespace Bootman.Domain
{
    /// <summary>Walking/working speed multipliers (equipment upgrades plug in here later).</summary>
    public struct WorkTiming
    {
        public float WalkVan, WalkCar, RearWalk, WalkSpeed, WorkSpeed, CameraLead;
        public static WorkTiming Default => new WorkTiming { WalkVan = 1.9f, WalkCar = 2.2f, RearWalk = 1.05f, WalkSpeed = 1, WorkSpeed = 1 };
        static float Clamp(float v, float lo, float hi) => Math.Max(lo, Math.Min(hi, v));
        /// <summary>installationTiming() from installation.js: distances in metres.</summary>
        public static WorkTiming FromDistances(float toVan, float toCar, float betweenTires) => new WorkTiming
        {
            WalkVan = Clamp(toVan / 3.3f, 1, 3), WalkCar = Clamp(toCar / 3.3f, 1.1f, 3.4f), RearWalk = Math.Max(1.05f, betweenTires / 3.3f), WalkSpeed = 1, WorkSpeed = 1
        };
    }

    public struct InstallFrame
    {
        public string Stage; public float Progress, Ease, Kneel, Reach, Pickup;
        public bool PickedUp, Front, Rear, Walking, Complete; public int InstalledCount; public bool CarryFront, CarryRear;
        public string Message;
    }

    public struct RemovalFrame
    {
        public float Kneel, Travel, Reach; public bool FrontOn, RearOn, Complete; public int Recovered; public string Message;
    }

    /// <summary>Presentation timelines ported from installation.js and removal.js. They never change GameState.</summary>
    public static class Timelines
    {
        static float Clamp01(float v) => Math.Max(0, Math.Min(1, v));
        static float Smooth(float v) { var p = Clamp01(v); return p * p * (3 - 2 * p); }

        struct Phase { public string Stage; public float Duration; public string Message; }

        static List<Phase> InstallPhases(WorkTiming t)
        {
            var raw = new (string, float, string)[]
            {
                ("frameRoute", t.CameraLead, "Heading back to your car for two boots."),
                ("walkVan", t.WalkVan, "Walking to your hatchback."),
                ("pickup", .9f, "Picking up two boots from the trunk."),
                ("carry", t.WalkCar, "Carrying two boots to the car."),
                ("frontKneel", .55f, "Kneeling at the front driver-side tire."),
                ("frontFit", 1.2f, "Attaching the front driver-side boot."),
                ("frontStand", .45f, "Front boot attached."),
                ("rearWalk", t.RearWalk, "Walking to the rear driver-side tire."),
                ("rearKneel", .55f, "Kneeling at the rear driver-side tire."),
                ("rearFit", 1.2f, "Attaching the rear driver-side boot."),
                ("rearStand", .45f, "Both driver-side boots attached."),
                ("finish", .3f, "Installation complete."),
            };
            var list = new List<Phase>();
            foreach (var (stage, d, msg) in raw)
            {
                if (!(d > 0)) continue;
                bool walk = stage == "walkVan" || stage == "carry" || stage == "rearWalk";
                float speed = stage == "frameRoute" ? 1 : walk ? (t.WalkSpeed > 0 ? t.WalkSpeed : 1) : (t.WorkSpeed > 0 ? t.WorkSpeed : 1);
                list.Add(new Phase { Stage = stage, Duration = d / speed, Message = msg });
            }
            return list;
        }

        public static float InstallationDuration(WorkTiming t) { float sum = 0; foreach (var p in InstallPhases(t)) sum += p.Duration; return sum; }

        /// <summary>Phase start/end times so presentation can place walking legs.</summary>
        public static bool PhaseWindow(WorkTiming t, string stage, out float start, out float end)
        {
            float c = 0; foreach (var p in InstallPhases(t)) { if (p.Stage == stage) { start = c; end = c + p.Duration; return true; } c += p.Duration; }
            start = end = 0; return false;
        }

        public static InstallFrame Installation(float elapsed, WorkTiming t)
        {
            float time = Math.Max(0, float.IsNaN(elapsed) ? 0 : elapsed);
            var list = InstallPhases(t); float work = t.WorkSpeed > 0 ? t.WorkSpeed : 1;
            float cursor = 0, progress = 1, grabAt = 0, frontAt = 0, rearAt = 0; var active = list[list.Count - 1];
            foreach (var ph in list)
            {
                if (time >= cursor && time < cursor + ph.Duration) { active = ph; progress = (time - cursor) / ph.Duration; }
                if (ph.Stage == "pickup") grabAt = cursor + ph.Duration * .55f;
                if (ph.Stage == "frontFit") frontAt = cursor + ph.Duration - .16f / work;
                if (ph.Stage == "rearFit") rearAt = cursor + ph.Duration - .16f / work;
                cursor += ph.Duration;
            }
            var st = active.Stage; float e = Smooth(progress);
            bool picked = time >= grabAt, front = time >= frontAt, rear = time >= rearAt;
            float kneel = st == "frontKneel" || st == "rearKneel" ? e : st == "frontFit" || st == "rearFit" ? 1 : st == "frontStand" || st == "rearStand" ? 1 - e : 0;
            return new InstallFrame
            {
                Stage = st, Progress = progress, Ease = e, PickedUp = picked, Front = front, Rear = rear,
                InstalledCount = (front ? 1 : 0) + (rear ? 1 : 0), CarryFront = picked && !front, CarryRear = picked && !rear,
                Kneel = kneel, Reach = kneel * (.65f + .35f * (float)Math.Sin(time * 13)),
                Pickup = st == "pickup" ? (float)Math.Sin(progress * Math.PI) : 0,
                Walking = st == "walkVan" || st == "carry" || st == "rearWalk", Message = active.Message, Complete = time >= cursor
            };
        }

        static readonly float[] RemovalBase = { .7f, .7f, 1.3f, .6f, 1.2f, .7f, 1.3f, .7f, .4f };

        static float RemovalPhaseDuration(int i, WorkTiming t, out float baseDur)
        {
            float d = i == 4 ? Math.Max(1.2f, t.RearWalk > 0 ? t.RearWalk : 1.2f) : RemovalBase[i];
            baseDur = i == 4 ? 1.2f : d;
            float speed = (i == 0 || i == 4) ? (t.WalkSpeed > 0 ? t.WalkSpeed : 1) : (t.WorkSpeed > 0 ? t.WorkSpeed : 1);
            return d / speed;
        }

        public static float RemovalDuration(WorkTiming t) { float sum = 0; for (int i = 0; i < RemovalBase.Length; i++) sum += RemovalPhaseDuration(i, t, out _); return sum; }

        public static RemovalFrame Removal(float elapsed, WorkTiming tm)
        {
            float real = Math.Max(0, float.IsNaN(elapsed) ? 0 : elapsed), remaining = real, t = 0;
            for (int i = 0; i < RemovalBase.Length; i++)
            {
                float d = RemovalPhaseDuration(i, tm, out var b);
                if (remaining >= d) { remaining -= d; t += b; } else { t += remaining / d * b; break; }
            }
            float kneel = 0, travel = 0; string msg = "Moving to the front driver-side tire.";
            if (t < .7f) { }
            else if (t < 1.4f) { kneel = Smooth((t - .7f) / .7f); msg = "Kneeling at the front tire."; }
            else if (t < 2.7f) { kneel = 1; msg = "Unlocking the front boot."; }
            else if (t < 3.3f) { kneel = 1 - Smooth((t - 2.7f) / .6f); msg = "Front boot recovered."; }
            else if (t < 4.5f) { travel = Smooth((t - 3.3f) / 1.2f); msg = "Moving to the rear driver-side tire."; }
            else if (t < 5.2f) { travel = 1; kneel = Smooth((t - 4.5f) / .7f); msg = "Kneeling at the rear tire."; }
            else if (t < 6.5f) { travel = 1; kneel = 1; msg = "Unlocking the rear boot."; }
            else if (t < 7.2f) { travel = 1; kneel = 1 - Smooth((t - 6.5f) / .7f); msg = "Rear boot recovered."; }
            else { travel = 1; msg = "Both boots recovered."; }
            bool front = t < 2.65f, rear = t < 6.45f;
            return new RemovalFrame
            {
                Kneel = kneel, Travel = travel, Message = msg, FrontOn = front, RearOn = rear,
                Recovered = (front ? 0 : 1) + (rear ? 0 : 1), Reach = kneel * (.65f + .35f * (float)Math.Sin(t * 13)),
                Complete = real >= RemovalDuration(tm) - 1e-6f
            };
        }
    }
}
