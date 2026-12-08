using System;
using System.Collections.Generic;

namespace Bootman.Domain
{
    public struct IncidentFrame { public string Stage, Message; public float Progress, Drive, Shock; public bool Impacted, Complete; }

    public struct RecoveryFrame
    {
        public string Stage, Message; public float Progress, FrontLift, RearLift, FrontWheelOff, RearWheelOff, Kneel, Reach, Travel;
        public bool Front, Rear, RearWork, JackVisible, Complete; public int Recovered;
    }

    /// <summary>
    /// Presentation timelines for the crash event, ported from reference-web/dist/crash.js: the driver tries to leave with
    /// both boots on, hits the boundary wall, Bootman assesses the damage, then jacks up each driver-side wheel to
    /// recover the two damaged boots. Like Timelines, these never change GameState.
    /// </summary>
    public static class CrashTimelines
    {
        static float Clamp(float v, float lo = 0, float hi = 1) => Math.Max(lo, Math.Min(hi, v));
        static float Smooth(float v) { var x = Clamp(v); return x * x * (3 - 2 * x); }

        /// <summary>incidentTiming: walking over to the wreck takes distance / 4 seconds, between 1 and 6.</summary>
        public static float ApproachSeconds(float distance) => Clamp(distance / 4f, 1, 6);

        static List<(string stage, float seconds, string message)> IncidentPhases(bool alreadyCrashed, float approach)
        {
            var list = new List<(string, float, string)>();
            if (!alreadyCrashed)
            {
                list.Add(("start", .8f, "The driver tries to leave with both boots still attached."));
                list.Add(("drive", 2.5f, "The booted car rolls toward the boundary wall."));
                list.Add(("impact", .65f, "CRUNCH! The car hits the wall. Both boots are damaged."));
                list.Add(("cry", 1f, "The driver is crying beside the dented car."));
            }
            list.Add(("approach", approach > 0 ? approach : 2f, "Walking over to assess the damaged boots."));
            list.Add(("shock", 2.7f, "Hands to face… the technician shakes his head."));
            list.Add(("ready", .5f, "The driver owes 15 credits for boot repair and removal."));
            return list;
        }

        static List<(string stage, float seconds, string message)> RecoveryPhases(float approach) => new List<(string, float, string)>
        {
            ("approach", approach > 0 ? approach : 1.5f, "Approaching the front driver-side wheel."),
            ("frontJack", 1f, "Positioning the jack at the front wheel."),
            ("frontLift", 1.2f, "Jacking up the front of the car."),
            ("frontWheelOff", 1.7f, "Removing the front wheel with its damaged boot attached."),
            ("frontBootOff", 1.8f, "Removing the damaged boot from the detached front wheel."),
            ("frontWheelOn", 1.6f, "Putting the front wheel back on the car."),
            ("frontLower", 1f, "Lowering the front and retrieving the jack."),
            ("rearWalk", 1.2f, "Moving the jack to the rear driver-side wheel."),
            ("rearJack", 1f, "Positioning the jack at the rear wheel."),
            ("rearLift", 1.2f, "Jacking up the rear of the car."),
            ("rearWheelOff", 1.7f, "Removing the rear wheel with its damaged boot attached."),
            ("rearBootOff", 1.8f, "Removing the damaged boot from the detached rear wheel."),
            ("rearWheelOn", 1.6f, "Putting the rear wheel back on the car."),
            ("rearLower", 1f, "Lowering the car and retrieving the jack."),
            ("finish", .8f, "Both wheels refitted. Two boots recovered for repair."),
        };

        static float Total(List<(string, float seconds, string)> list) { float t = 0; foreach (var p in list) t += p.seconds; return t; }

        static int Active(float elapsed, List<(string stage, float seconds, string message)> list, out float progress, out bool complete)
        {
            float t = Math.Max(0, float.IsNaN(elapsed) || float.IsInfinity(elapsed) ? 0 : elapsed), cursor = 0; int index = list.Count - 1; progress = 1;
            for (int i = 0; i < list.Count; i++)
            {
                if (t >= cursor && t < cursor + list[i].seconds) { index = i; progress = (t - cursor) / list[i].seconds; }
                cursor += list[i].seconds;
            }
            complete = t >= cursor; return index;
        }

        public static float IncidentDuration(bool alreadyCrashed = false, float approach = 0) => Total(IncidentPhases(alreadyCrashed, approach));

        /// <summary>alreadyCrashed = the save was reloaded after the impact: skip straight to Bootman walking over.</summary>
        public static IncidentFrame Incident(float elapsed, bool alreadyCrashed = false, float approach = 0)
        {
            var list = IncidentPhases(alreadyCrashed, approach); int i = Active(elapsed, list, out var progress, out var complete); var stage = list[i].stage;
            return new IncidentFrame
            {
                Stage = stage, Progress = progress, Message = list[i].message, Complete = complete,
                Drive = stage == "start" ? 0 : stage == "drive" ? Smooth(progress) : 1,
                Impacted = alreadyCrashed || stage != "start" && stage != "drive", Shock = stage == "shock" ? 1 : 0,
            };
        }

        public static float RecoveryDuration(float approach = 0) => Total(RecoveryPhases(approach));

        public static RecoveryFrame Recovery(float elapsed, float approach = 0)
        {
            var list = RecoveryPhases(approach); int index = Active(elapsed, list, out var progress, out var complete); float p = Smooth(progress);
            int Find(string stage) => list.FindIndex(x => x.stage == stage);
            float Span(int from, int to) => index < from || index > to ? 0 : index == from ? p : index == to ? 1 - p : 1;
            bool frontOff = index > 4 || index == 4 && progress >= .9f, rearOff = index > 11 || index == 11 && progress >= .9f;
            float time = Math.Max(0, float.IsNaN(elapsed) ? 0 : elapsed);
            return new RecoveryFrame
            {
                Stage = list[index].stage, Message = list[index].message, Progress = progress, Complete = complete,
                FrontLift = Span(Find("frontLift"), Find("frontLower")), RearLift = Span(Find("rearLift"), Find("rearLower")),
                FrontWheelOff = Span(Find("frontWheelOff"), Find("frontWheelOn")), RearWheelOff = Span(Find("rearWheelOff"), Find("rearWheelOn")),
                Front = !frontOff, Rear = !rearOff, Recovered = (frontOff ? 1 : 0) + (rearOff ? 1 : 0), RearWork = index >= 7,
                Kneel = index == 0 || index == 7 || index == 14 ? 0 : 1, Reach = (float)Math.Sin(time * 9) * .25f + .7f,
                JackVisible = index >= 1 && index <= 13, Travel = list[index].stage == "rearWalk" ? p : index > 7 ? 1 : 0,
            };
        }
    }
}
