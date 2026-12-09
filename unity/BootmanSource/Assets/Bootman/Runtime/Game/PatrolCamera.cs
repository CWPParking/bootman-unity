using Bootman.Domain;
using UnityEngine;

namespace Bootman.Game
{
    /// <summary>
    /// Patrol camera. Replaces the old "always fit the whole lot" view, which left Bootman and the clamps tiny:
    ///  - Patrol: follows Bootman from close enough to read his uniform (north stays up, as in the lot layout).
    ///    Drag pans, pinch or scroll zooms between the close view and the whole lot; after a pan it stays put for a
    ///    few seconds before following again.
    ///  - Work: while a boot is fitted or removed it swings low to the driver's side of the car so both driver-side
    ///    wheels, both clamps and Bootman kneeling fill the frame, then eases back.
    /// All motion is damped. Uses unscaled time so it still settles while the patrol is paused.
    /// </summary>
    public sealed class PatrolCamera
    {
        public const float PatrolPitch = 52f, WorkPitch = 38f, MinDistance = 9f;
        /// <summary>Ground width the close patrol view shows across the screen, in metres.</summary>
        public const float CloseViewWidth = 15f;
        const float HoldAfterPan = 4f;

        readonly Camera _cam;
        Vector3 _target; float _distance, _fitDistance, _closeDistance, _aspect = -1, _panHold;
        Vector3 _pos; Quaternion _rot; bool _snapped;
        Vector3 _workFocus, _workOutward, _workForward; bool _hasWork; float _work;

        public PatrolCamera(Camera cam) { _cam = cam; }

        /// <summary>True when zoomed out to the whole lot.</summary>
        public bool Overview => _distance >= _fitDistance - .5f;
        public float Distance => _distance;

        /// <summary>Distance at which the given ground width spans the screen.</summary>
        public static float DistanceForWidth(float width, float fovYDeg, float aspect)
            => width / (2f * Mathf.Tan(fovYDeg * .5f * Mathf.Deg2Rad) * Mathf.Max(.2f, aspect));

        /// <summary>Share of the screen height a figure of the given height takes at this distance.</summary>
        public static float ScreenShare(float height, float distance, float fovYDeg)
            => height / (2f * distance * Mathf.Tan(fovYDeg * .5f * Mathf.Deg2Rad));

        /// <summary>The lot being patrolled; set by PatrolDirector when Bootman travels. Bounds and centre follow it.</summary>
        public LotGeometry Geometry = LotGeometry.Front;
        LotGeometry G => Geometry ?? LotGeometry.Front;
        Vector3 LotCentre => new Vector3(G.Centre.X, 0, G.Centre.Z);

        void Refit()
        {
            _aspect = _cam.aspect;
            // Whole lot: pull back until the lot, entrance and cafe front fit between the stat bar and the vehicle sheet.
            var pitch = Quaternion.Euler(56, 0, 0);
            var pts = new[] { new Vector3(G.MinX - .5f, 0, G.MinZ - 3f), new Vector3(G.MaxX + .5f, 0, G.MinZ - 3f), new Vector3(G.MinX - .5f, 4, G.MaxZ + 4.5f), new Vector3(G.MaxX + .5f, 4, G.MaxZ + 4.5f) };
            var keepPos = _cam.transform.position; var keepRot = _cam.transform.rotation;
            float lo = 10, hi = 200;
            for (int i = 0; i < 30; i++)
            {
                float d = (lo + hi) / 2;
                _cam.transform.SetPositionAndRotation(LotCentre - pitch * Vector3.forward * d, pitch);
                bool fits = true;
                foreach (var p in pts) { var v = _cam.WorldToViewportPoint(p); if (!(v.z > 0 && v.x > .02f && v.x < .98f && v.y > .16f && v.y < .86f)) { fits = false; break; } }
                if (fits) hi = d; else lo = d;
            }
            _cam.transform.SetPositionAndRotation(keepPos, keepRot);
            _fitDistance = hi;
            _closeDistance = Mathf.Clamp(DistanceForWidth(CloseViewWidth, _cam.fieldOfView, _aspect), 20f, _fitDistance);
        }

        /// <summary>Call when the patrol starts: snaps to the close view on Bootman.</summary>
        public void EnterPatrol(Vector3 bootman)
        {
            Refit();
            _distance = _closeDistance; _target = ClampTarget(Ground(bootman)); _panHold = 0; _work = 0; _hasWork = false; _snapped = false;
        }

        /// <summary>Switches between the close follow view and the whole lot.</summary>
        /// <summary>Whole-lot view (used when arriving at another lot).</summary>
        public void ShowOverview() { _distance = _fitDistance; _panHold = 0; }
        public void ToggleOverview() { _distance = Overview ? _closeDistance : _fitDistance; _panHold = 0; }

        /// <summary>Pinch/scroll zoom: factor above 1 zooms out.</summary>
        public void Zoom(float factor)
        {
            if (_fitDistance <= 0) return;
            _distance = Mathf.Clamp(_distance * Mathf.Clamp(factor, .5f, 2f), MinDistance, _fitDistance);
        }

        /// <summary>Drag pan in screen pixels (the ground follows the finger).</summary>
        public void Pan(Vector2 screenDelta)
        {
            if (_work > .5f || Screen.height <= 0) return;
            float metresPerPixel = 2f * _distance * Mathf.Tan(_cam.fieldOfView * .5f * Mathf.Deg2Rad) / Screen.height;
            _target = ClampTarget(_target + new Vector3(-screenDelta.x * metresPerPixel, 0, -screenDelta.y * metresPerPixel / Mathf.Sin(PatrolPitch * Mathf.Deg2Rad)));
            _panHold = HoldAfterPan;
        }

        /// <summary>Tells the camera which car is being worked on (centre, unit vector out of the driver's side, unit forward).</summary>
        public void SetWork(Vector3 carCentre, Vector3 driverSideOut, Vector3 carForward, float carWidth)
        {
            _hasWork = true; _workOutward = driverSideOut.normalized; _workForward = carForward.normalized;
            _workFocus = carCentre + _workOutward * (carWidth / 2 + .25f) + Vector3.up * .45f;
        }
        public void ClearWork() { _hasWork = false; }
        /// <summary>Frame the work car on its own, wherever Bootman stands (used to show a car someone else booted).</summary>
        public bool WorkCarOnly;

        Vector3 _selection; bool _hasSelection;
        /// <summary>The car the player is inspecting (or null). The patrol view frames it together with Bootman;
        /// choosing a different car cancels any pan hold so the view goes straight to it.</summary>
        public void SetSelection(Vector3? carCentre)
        {
            if (carCentre.HasValue && (!_hasSelection || (Ground(carCentre.Value) - _selection).sqrMagnitude > .01f)) _panHold = 0;
            _hasSelection = carCentre.HasValue; if (_hasSelection) _selection = Ground(carCentre.Value);
        }

        /// <summary>Where the patrol view wants to look: the inspected car (leaning toward Bootman when he is near), else Bootman.</summary>
        Vector3 Interest(Vector3 bootman)
        {
            if (!_hasSelection) return Ground(bootman);
            float near = Mathf.Clamp01(1 - (Ground(bootman) - _selection).magnitude / 8f);
            return Vector3.Lerp(_selection, Ground(bootman), .35f * near);
        }

        static Vector3 Ground(Vector3 p) => new Vector3(p.x, 0, p.z);

        Vector3 ClampTarget(Vector3 t)
        {
            // Keep the view on the property: the closer the zoom, the further the target may travel from the centre.
            float k = _fitDistance > 0 ? Mathf.Clamp01(1 - (_distance - MinDistance) / Mathf.Max(1, _fitDistance - MinDistance)) : 1;
            float halfX = (G.MaxX - G.MinX) / 2 * k, halfZ = (G.MaxZ - G.MinZ + 6) / 2 * k;
            var c = LotCentre;
            return new Vector3(Mathf.Clamp(t.x, c.x - halfX, c.x + halfX), 0, Mathf.Clamp(t.z, c.z - halfZ, c.z + halfZ));
        }

        bool OnProperty(Vector3 p) => p.x > G.MinX + 1 && p.x < G.MaxX - 1 && p.z > G.MinZ - 4 && p.z < G.MaxZ - 1.5f;

        /// <summary>Call every frame while patrolling.</summary>
        public void Tick(float dt, Vector3 bootman, bool working)
        {
            dt = Mathf.Min(dt, .05f);
            if (_aspect < 0 || Mathf.Abs(_cam.aspect - _aspect) > .001f) { bool wasFit = _aspect > 0 && Overview; Refit(); _distance = wasFit ? _fitDistance : Mathf.Clamp(_distance <= 0 ? _closeDistance : _distance, MinDistance, _fitDistance); }

            // Patrol framing
            _panHold = Mathf.Max(0, _panHold - dt);
            if (working) _panHold = 0;
            if (Overview) _target = Vector3.Lerp(_target, LotCentre, 1 - Mathf.Exp(-dt * 4));
            else if (_panHold <= 0) _target = Vector3.Lerp(_target, ClampTarget(Interest(bootman)), 1 - Mathf.Exp(-dt * 3.5f));
            _target = ClampTarget(_target);
            var patrolRot = Quaternion.Euler(Overview ? 56 : PatrolPitch, 0, 0);
            var patrolPos = _target - patrolRot * Vector3.forward * _distance;

            // Work framing: only once Bootman is at the car (he first walks to the trunk for the boots)
            Vector3 workPos = patrolPos; Quaternion workRot = patrolRot; bool wantWork = false;
            if (working)
            {
                float d = _cam.aspect < 1 ? 8.5f : 7f;
                if (_hasWork && (WorkCarOnly || (Ground(bootman) - Ground(_workFocus)).magnitude < 5f))
                {
                    // Look in from the driver's side, turned a little along the car so both wheels separate; prefer the
                    // side that keeps the view closest to north-up, and stay on the property (never inside the cafe).
                    Vector3 best = Vector3.zero; bool found = false;
                    foreach (float turn in new[] { .45f, -.45f })
                    {
                        var look = (-_workOutward + _workForward * turn).normalized;
                        var rot = Quaternion.LookRotation(Quaternion.AngleAxis(WorkPitch, Vector3.Cross(Vector3.up, look)) * look, Vector3.up);
                        // Aim between the car's side and Bootman so he is never cut off at the frame edge
                        var focus = WorkCarOnly ? _workFocus : Vector3.Lerp(_workFocus, new Vector3(bootman.x, _workFocus.y, bootman.z), .55f);
                        var pos = focus - rot * Vector3.forward * (d + 1f);
                        if (!OnProperty(pos)) continue;
                        if (!found || look.z > best.z) { best = look; workPos = pos; workRot = rot; found = true; }
                    }
                    wantWork = found;
                }
                if (!wantWork)
                {
                    // Trunk pickup, carrying and stowing: close behind Bootman, north-up
                    workRot = Quaternion.Euler(46, 0, 0); workPos = Ground(bootman) + Vector3.up * .7f - workRot * Vector3.forward * (d + 3.5f); wantWork = true;
                }
            }
            _work = Mathf.MoveTowards(_work, wantWork ? 1 : 0, dt / .6f);
            float k = Mathf.SmoothStep(0, 1, _work);
            var goalPos = Vector3.Lerp(patrolPos, workPos, k); var goalRot = Quaternion.Slerp(patrolRot, workRot, k);
            if (!_snapped) { _pos = goalPos; _rot = goalRot; _snapped = true; }
            float follow = 1 - Mathf.Exp(-dt * 9f);
            _pos = Vector3.Lerp(_pos, goalPos, follow); _rot = Quaternion.Slerp(_rot, goalRot, follow);
            _cam.transform.SetPositionAndRotation(_pos, _rot);
        }
    }
}
