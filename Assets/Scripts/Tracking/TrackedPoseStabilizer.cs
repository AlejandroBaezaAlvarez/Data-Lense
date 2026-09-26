using UnityEngine;

namespace DataLense.Tracking
{
    /// <summary>
    /// Holds the visualization still while the marker is still, without the lag a
    /// plain low-pass filter costs when the marker really moves.
    /// <para>
    /// Marker pose estimation always carries residual noise, even on a target
    /// sitting motionless on a table. That noise is invisible on content the size
    /// of the marker, but this visualization is hundreds of marker units tall and
    /// pivots around the marker origin, so the same wobble travels a long way by
    /// the time it reaches the top of a chart.
    /// </para>
    /// <para>
    /// Most of the work is not smoothing, it is refusing to copy the part of the
    /// pose the geometry multiplies. With the content roughly 377 marker widths tall
    /// on a pivot at the marker, a degree of marker <i>tilt</i> sweeps the top of a
    /// chart through about 1.8% of its own height, while a degree of <i>turn</i>
    /// about the standing axis only spins it where it is and a millimetre of
    /// translation stays a millimetre. Filtering cannot win that: holding the tilt
    /// error under a fifth of a degree — what it takes for the top to sit still —
    /// needs a cutoff near 0.5 Hz, which lags every real movement by a third of a
    /// second. So <see cref="Upright"/> damps the tilt on its own and leaves the turn
    /// and the translation alone. It costs nothing, because a marker lying on a table
    /// does not tilt: nearly all of that reading was noise to begin with.
    /// </para>
    /// <para>
    /// What is left over is ordinary jitter, and that is what the filter is for. A
    /// fixed dead zone barely helps: the estimated pose does not rattle inside a box,
    /// it wanders, so any gate wide enough to swallow the wander also swallows real
    /// movement. A fixed smoothing time does kill the shake, but it lags every real
    /// move by the same amount. So the cutoff adapts to speed (the one-euro filter,
    /// Casiez et al. 2012): at rest the filter is very slow and the noise disappears;
    /// the faster the marker actually moves, the wider it opens, until it is
    /// effectively following the raw pose.
    /// </para>
    /// <para>
    /// Four details decide whether that works at all, and each one is a way an
    /// earlier version of this file shook:
    /// </para>
    /// <list type="bullet">
    /// <item><b>One cutoff for the whole pose.</b> Position and rotation used to get
    /// a cutoff each, derived from a speed each. Measured in different units, the two
    /// never agreed: translating the marker barely moves content this tall relative
    /// to its own size, so the position speed never came near its reference and the
    /// position filter stayed pinned at its slowest setting, while the rotation
    /// filter — fed degrees per second, which a hand passes without effort — opened
    /// all the way. That is a rigid object filtered non-rigidly, and it shook only
    /// while the marker moved: the chart followed raw rotation, noise and all, around
    /// a pivot a fifth of a second behind it. There is now a single speed and a
    /// single cutoff, applied to position and rotation alike.</item>
    /// <item><b>Speed is measured at the top of the content, not at the marker.</b>
    /// What the eye catches is how far the tip of the chart travels, and one radian
    /// of marker rotation carries it as far as a whole content height of translation
    /// does. Expressing both in content heights per second is what lets one number
    /// stand for the pair, and it keeps meaning the same thing while the pinch zoom
    /// changes the scale.</item>
    /// <item>The speed estimate is a <b>signed</b> vector, low-passed before its
    /// magnitude is taken. Smoothing the magnitude instead lets jitter — which is
    /// always positive once you take a distance — masquerade as real speed, so the
    /// filter opens up and passes the very noise it exists to remove.</item>
    /// <item>The speed is measured only on frames where the tracker actually
    /// produced a new pose. The camera runs near 30 Hz and the render loop at 60+,
    /// so half the frames see zero movement and the other half see a double step;
    /// treating those as real speed makes the filter flicker between smoothing hard
    /// and not smoothing at all.</item>
    /// </list>
    /// <para>
    /// The filter is also never allowed to open past what the tracker's own sample
    /// rate supports. A 12 Hz cutoff on poses arriving at 30 Hz does not follow the
    /// marker any more closely; it just replays the staircase between samples at the
    /// render rate, which reads as shaking — and, again, only while the marker moves.
    /// So the ceiling comes from the measured interval between samples: whatever the
    /// sliders say, it always smooths over at least a sample and a half.
    /// </para>
    /// <para>
    /// How much noise there is to reject is measured rather than assumed, because a
    /// number tuned against one room's lighting is wrong in the next one. The
    /// component tracks the floor of its own speed reading — quick to follow it down,
    /// slow to follow it up, so it settles at the quiet level and ignores gestures —
    /// and counts only speed above that floor as real movement.
    /// </para>
    /// <para>
    /// Losing the target is handled as plainly as possible. A short loss is ridden
    /// out: the filter keeps running against the pose the provider left behind, which
    /// simply converges onto the parent, so nothing kicks. Only a loss that outlasts
    /// <see cref="lostGrace"/> counts, and then the object is handed back to its
    /// parent at the offset it was authored with — the filter has converged there
    /// already, so that is not a jump either. When the target returns this takes the
    /// marker's pose as it is and damps hard for <see cref="settleTime"/>, because a
    /// tracker that has just re-detected a target is still converging and those first
    /// frames shake far more than normal tracking. Anything cleverer — holding the
    /// pose while lost, gliding back into place afterwards — fought the tracker
    /// instead of filtering it.
    /// </para>
    /// <para>
    /// It only writes position and rotation, never scale, so the pinch zoom in
    /// VisualizacionOrbit (which moves localScale) keeps working untouched.
    /// </para>
    /// </summary>
    // Every visualizer places its labels in LateUpdate, by projecting the world
    // position of an anchor onto a screen-space canvas. This component writes that
    // world position, also in LateUpdate, and Unity does not define the order
    // between two components that have not asked for one — so on any frame where a
    // visualizer ran first, its labels were projected from the pose of the frame
    // before while the geometry already had this frame's, and the text swam over a
    // chart that was itself perfectly steady. Running first makes the pose final
    // before anybody reads it.
    [DefaultExecutionOrder(-100)]
    [DisallowMultipleComponent]
    public class TrackedPoseStabilizer : MonoBehaviour
    {
        // Every knob reads the same way on purpose: 0 = none of what the name says,
        // 1 = as much as it goes. The first version exposed cutoff frequencies in Hz,
        // where turning the dial up meant *less* smoothing — which is exactly how it
        // ended up pinned at the maximum with the shake untouched.

        [Header("Master switch")]
        [Tooltip("Off = the visualization rides the marker raw, exactly as it would if this " +
                 "component had never been added: the authored offset, no smoothing, no upright " +
                 "correction. Safe to flip during Play to compare the two side by side. Turning " +
                 "it back on re-acquires the pose and runs the settling window.")]
        public bool stabilize = true;

        [Header("Stillness — how quiet it is while the marker is still")]
        [Tooltip("Higher = stiller. Costs no perceptible lag: it only applies while the " +
                 "marker is not moving. This is the knob for residual shake.")]
        [Range(0f, 1f)] public float stillness = 0.8f;

        [Header("Catch-up — how fast it follows a real movement")]
        [Tooltip("Higher = less lag when the marker actually moves, at the price of letting " +
                 "a little more jitter through while it is moving. Even at 1 it stays inside " +
                 "what the tracker's sample rate can actually carry.")]
        [Range(0f, 1f)] public float catchUp = 1f;

        [Tooltip("How long the filter stays open after a movement ends. It always opens " +
                 "immediately; this only controls the closing. Raise it if it keeps " +
                 "closing in the middle of a gesture.")]
        [Range(0f, 1f)] public float velocitySmoothing = 0.5f;

        [Tooltip("1 = the filter opens in proportion to speed, so a hand tremor (slow but " +
                 "constant) opens it nearly as much as a real move. 2 = slow wobble barely " +
                 "opens it and only decisive movement does.")]
        [Range(1f, 3f)] public float responseCurve = 2f;

        [Header("Upright — how much of the marker's tilt the content copies")]
        [Tooltip("1 = the content stands upright and tilting the marker no longer tilts it. " +
                 "0 = it copies the marker's orientation exactly. Tilt is the one part of the " +
                 "pose that the height of this content multiplies, so this is the knob that " +
                 "matters most for shake — far more than any amount of smoothing. Turning the " +
                 "marker flat on the table still turns the content at either setting.")]
        [Range(0f, 1f)] public float upright = 0.85f;

        // Hz. Cutoffs the sliders above map onto.
        private const float StillestCutoff = 0.15f, LoosestCutoff = 4f;
        private const float SlowestReleaseCutoff = 0.2f, FastestReleaseCutoff = 4f;
        private const float AttackCutoff = 8f;   // how fast the filter may open (not a slider)
        // Longer than any normal gap between tracker samples (~33 ms at 30 Hz), short
        // enough to notice within a frame or two that the pose has gone quiet.
        private const float StaleSampleTime = 0.15f;
        private const float MaxExtraCutoff = 12f;
        // The ceiling matters as much as the slope. 12 Hz was the same as not
        // filtering at all at 60 fps, so a marker in motion passed every bit of its
        // noise straight through — and a moving marker is blurrier, so its pose is
        // noisier than a still one, not cleaner. 6 Hz still follows a fast move to
        // within about 27 ms.
        private const float TightestCeiling = 2f, LoosestCeiling = 6f;
        // Whatever the sliders ask for, smooth over at least this many tracker
        // samples. Below that the filter is not following the marker, it is
        // reproducing the steps between samples at the render rate.
        private const float MinSmoothedSamples = 1.5f;

        // What counts as a decisive movement, in content heights per second measured
        // at the top of the content: 1 is roughly 60 deg/s of marker rotation, or
        // sliding the marker by the whole height of the chart in a second.
        private const float ReferenceTipSpeed = 1f;

        // The noise floor follows the speed reading down quickly and up slowly, so it
        // settles on the quiet level instead of averaging the gestures in with it.
        private const float NoiseFloorFallRate = 1.5f, NoiseFloorRiseRate = 0.25f;
        // How far above the floor a reading has to be to count as movement, and how
        // high the floor may go — a bad lock should not be able to gate out a real
        // gesture.
        private const float NoiseFloorMargin = 2f, MaxNoiseFloor = 0.2f;

        // How slowly the content's up-axis may follow the marker's at upright = 1.
        // Deliberately a very slow filter and not a hard lock: a lock needs a
        // reference orientation, and one captured on a bad first frame would stay
        // wrong for as long as the target held. Two seconds of time constant is
        // "does not tilt" for anything done by hand, and it still rights itself.
        private const float UprightCutoff = 0.08f;
        private const float PosEps = 0.0004f;
        private const float RotEpsDeg = 0.03f;
        private const float MinEnterSpeed = 0.06f;
        private const float ExitRatio = 0.4f;
        private const float StillDelay = 0.35f;

        private float RestCutoff => Mathf.Lerp(LoosestCutoff, StillestCutoff, stillness);
        private float ReleaseCutoff => Mathf.Lerp(FastestReleaseCutoff, SlowestReleaseCutoff, velocitySmoothing);

        /// <summary>
        /// The widest the filter may open: what the sliders allow, and never wider
        /// than the tracker's own sample rate can carry.
        /// </summary>
        private float Ceiling => Mathf.Min(
            Mathf.Lerp(TightestCeiling, LoosestCeiling, catchUp),
            1f / (2f * Mathf.PI * MinSmoothedSamples * Mathf.Max(0.001f, sampleInterval)));

        /// <summary>
        /// Cutoff for content whose tip is moving at <paramref name="tipSpeed"/>
        /// content heights per second. Below the reference the curve keeps the filter
        /// almost shut, which is what separates a hand tremor from a gesture: both are
        /// movement, but one is several times faster than the other.
        /// </summary>
        private float CutoffFor(float tipSpeed)
        {
            float moving = Mathf.Max(0f, tipSpeed - noiseFloor * NoiseFloorMargin) / ReferenceTipSpeed;
            float extra = MaxExtraCutoff * catchUp * Mathf.Pow(moving, responseCurve);
            return Mathf.Min(RestCutoff + extra, Ceiling);
        }

        [Header("Re-acquisition — the shake right after the target comes back")]
        [Tooltip("Seconds of extra damping after the marker is found again. A tracker that " +
                 "has just re-detected a target needs a moment to converge, and those first " +
                 "frames are far noisier than normal tracking.")]
        [Range(0f, 2f)] public float settleTime = 0.35f;

        [Tooltip("Seconds of tracking loss to ignore before treating it as a real loss. " +
                 "Re-detecting a target flickers between states for a moment, and without " +
                 "this every flicker restarts the settling window.")]
        [Range(0f, 1f)] public float lostGrace = 0.25f;

        [Header("Diagnostics")]
        [Tooltip("Logs the measured speed, the noise floor it settled on and the resulting " +
                 "cutoff once a second. Hold the marker still and read the speed: that number " +
                 "is the noise floor, and it is what the tuning above has to be set against.")]
        public bool logMeasurements;

        private UnifiedTrackable trackable;
        private Transform source;          // the tracked transform we follow (the marker)
        private Vector3 baseLocalPosition; // where the author placed this object on the marker
        private Quaternion baseLocalRotation;

        private Vector3 shownPosition;
        private Quaternion shownRotation;
        private Vector3 sampledPosition;   // last pose the tracker actually produced
        private Quaternion sampledRotation;
        // Two estimates of the same velocity: one quick to react, one slow to let go.
        // Taking the larger of the two gives the filter a fast attack and a slow
        // release: it opens the instant you start moving (no lag at the start of a
        // gesture, which is where the delay showed most) and closes gently afterwards,
        // so it does not shut between two strokes of the same movement.
        private Vector3 velocityFast, velocitySlow;               // signed, units per second
        private Vector3 angularVelocityFast, angularVelocitySlow; // signed, degrees per second
        private float sampleInterval = 1f / 30f;  // measured gap between tracker poses
        private float noiseFloor;                 // content heights per second
        private bool hasNoiseFloor;
        private Vector3 stableUp;                 // the up-axis the content actually stands on
        private bool hasUp;
        private float sinceSample;
        private float sinceLog;
        private float sinceAcquired;
        private float sinceLost;
        private bool hasPose;
        private bool isMoving;
        // True while the transform has been handed back to the parent, so the release
        // happens once on the way down instead of every frame.
        private bool released;
        private bool hasBase;
        private float stillTimer;

        private void Awake()
        {
            source = transform.parent;
            // Captured once, before anything overwrites the transform: from here on
            // the local pose holds the *filtered* result, not the authored offset.
            baseLocalPosition = transform.localPosition;
            baseLocalRotation = transform.localRotation;
            hasBase = true;

            trackable = GetComponentInParent<UnifiedTrackable>();
            if (trackable == null) trackable = Object.FindAnyObjectByType<UnifiedTrackable>();
            if (source == null)
                Debug.LogWarning("[Tracking] TrackedPoseStabilizer needs a tracked parent; disabling.");
        }

        private void OnDisable()
        {
            // The noise floor is the one thing not worth keeping across a disable: it
            // is cheap to remeasure and the room may be different by the time this
            // comes back. Everything else, including handing the transform back, is
            // the same thing a real loss of tracking does.
            hasNoiseFloor = false;
            ReleaseToParent();
        }

        /// <summary>
        /// Hands the transform back to the parent at the pose the object was authored
        /// with, and forgets the filter state.
        /// <para>
        /// This is what "not stabilised" has to mean, and it is not the same as merely
        /// not running. From its first frame this component writes a WORLD pose, so the
        /// object's local transform stops holding the authored offset and starts holding
        /// the filtered result (see <see cref="Awake"/>). Stopping without restoring it
        /// leaves the object riding the marker at whatever offset the filter happened to
        /// be at — and with <see cref="upright"/> above zero that offset has the tilt
        /// correction baked into it, frozen, so the content sits crooked and then tilts
        /// with the marker on top of that. Which is worse than never having stabilised.
        /// </para>
        /// </summary>
        private void ReleaseToParent()
        {
            hasPose = false;
            hasUp = false;
            isMoving = false;
            stillTimer = 0f;
            velocityFast = velocitySlow = Vector3.zero;
            angularVelocityFast = angularVelocitySlow = Vector3.zero;
            released = true;
            // Nothing to restore if Awake never captured it.
            if (!hasBase) return;
            transform.localPosition = baseLocalPosition;
            transform.localRotation = baseLocalRotation;
        }

        // LateUpdate: whatever the provider did to the marker this frame has already
        // happened, so the pose we read is the final one.
        private void LateUpdate()
        {
            if (source == null) return;

            // Master switch. "Off" has to be indistinguishable from this component not
            // being on the object at all, and that takes more than skipping the filter:
            // by now the local transform holds a filtered pose, not the authored offset,
            // so it has to be handed back. Done once on the way down rather than every
            // frame, because a component that is not here does not write the transform
            // every frame either.
            if (!stabilize)
            {
                if (!released) ReleaseToParent();
                return;
            }
            released = false;

            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            // A brief loss is ridden out rather than reacted to: re-detection flickers
            // between states for a few frames, and the filter converging onto a parent
            // that has stopped moving is exactly the right thing to be doing meanwhile.
            // Past the grace period the object goes back to riding its parent at the
            // authored offset — which it has converged to by then, so nothing jumps.
            // Returning immediately instead, as this used to, left the transform
            // holding whatever local offset the filter lag happened to be at, and rode
            // the marker at that wrong offset for the length of the loss; since a
            // target flickers precisely when you move it, that was a kick per flicker.
            if (trackable != null && !trackable.IsTracked)
            {
                sinceLost += dt;
                if (sinceLost > lostGrace) { ReleaseToParent(); return; }
            }
            else sinceLost = 0f;

            Vector3 targetPosition = source.TransformPoint(baseLocalPosition);
            // The marker's pose as the tracker reports it. Everything that has to
            // notice a new tracker sample works on this one, because the upright
            // correction below moves every frame and would make every frame look
            // like a fresh sample — which is exactly the sample rate the ceiling is
            // measured from.
            Quaternion rawRotation = source.rotation * baseLocalRotation;
            // The content as it is actually drawn, pinch zoom included. Every speed
            // below is measured in these, so the tuning survives the user zooming.
            float contentHeight = Mathf.Max(0.0001f, transform.lossyScale.y);

            if (!hasPose) { Acquire(targetPosition, rawRotation); return; }

            // Straight after re-acquisition the pose jumps around while the tracker
            // converges. Those jumps look like very fast movement, so the filter would
            // open all the way and pass them through — which is exactly the moment it
            // should be doing the opposite. Damping fades back out over settleTime.
            sinceAcquired += dt;
            float settled = settleTime > 0.0001f ? Mathf.Clamp01(sinceAcquired / settleTime) : 1f;

            sinceSample += dt;
            float posMoved = (targetPosition - sampledPosition).sqrMagnitude;
            float rotMoved = Quaternion.Angle(rawRotation, sampledRotation);
            if (posMoved > PosEps * PosEps || rotMoved > RotEpsDeg)
                UpdateVelocity(targetPosition, rawRotation);
            else if (sinceSample > StaleSampleTime)
            {
                // A tracker that has stopped producing new poses is a marker that has
                // stopped moving. Without this the velocity estimate simply froze at
                // whatever it last measured, so after moving the target the filter
                // stayed wide open for good and every bit of noise came through — the
                // visualization was still on the first lock and shaky ever after.
                float decay = Alpha(ReleaseCutoff, dt);
                velocityFast = Vector3.Lerp(velocityFast, Vector3.zero, decay);
                velocitySlow = Vector3.Lerp(velocitySlow, Vector3.zero, decay);
                angularVelocityFast = Vector3.Lerp(angularVelocityFast, Vector3.zero, decay);
                angularVelocitySlow = Vector3.Lerp(angularVelocitySlow, Vector3.zero, decay);
            }

            float tipSpeed = TipSpeed(contentHeight);
            if (!isMoving) UpdateNoiseFloor(tipSpeed, dt);

            float enter = Mathf.Max(noiseFloor * NoiseFloorMargin, MinEnterSpeed);
            if (!isMoving)
            {
                if (tipSpeed > enter) { isMoving = true; stillTimer = 0f; }
            }
            else if (tipSpeed < enter * ExitRatio)
            {
                stillTimer += dt;
                if (stillTimer >= StillDelay)
                {
                    isMoving = false;
                    velocityFast = velocitySlow = Vector3.zero;
                    angularVelocityFast = angularVelocitySlow = Vector3.zero;
                }
            }
            else stillTimer = 0f;

            bool degraded = trackable != null && trackable.IsDegraded;
            if (degraded) { isMoving = false; stillTimer = 0f; }

            // One cutoff, one blend factor, both halves of the pose. Filtering the
            // rotation faster than the position (or the other way round) shears a
            // rigid object: the chart leans out of the pivot it is standing on, which
            // on content this tall is a far bigger artefact than the lag either filter
            // was trying to avoid.
            float stillCutoff = Mathf.Lerp(RestCutoff * 0.3f, RestCutoff, settled);
            float moveCutoff = Mathf.Lerp(RestCutoff, CutoffFor(tipSpeed), settled);
            float cutoff = isMoving && !degraded ? moveCutoff : stillCutoff;
            float alpha = Alpha(cutoff, dt);

            // Take the tilt out before filtering, not after: the filter then works on
            // the pose the content is actually going to be drawn at, and the leftover
            // shake it has to deal with is the small kind.
            Quaternion targetRotation = Upright(rawRotation, cutoff, dt);

            shownPosition = Vector3.Lerp(shownPosition, targetPosition, alpha);
            shownRotation = Quaternion.Slerp(shownRotation, targetRotation, alpha);

            transform.SetPositionAndRotation(shownPosition, shownRotation);

            if (logMeasurements) LogMeasurements(dt, tipSpeed, cutoff, rawRotation);
        }

        /// <summary>
        /// Damps the tilt of the content's up-axis while leaving the turn about it
        /// alone.
        /// <para>
        /// The content stands hundreds of marker widths tall on a pivot at the
        /// marker, so the direction of that axis is the one part of the pose the
        /// geometry multiplies. A degree of marker tilt sweeps the top of a chart
        /// through several marker widths; a degree of turn about the axis only spins
        /// it where it stands, and a millimetre of translation stays a millimetre.
        /// No cutoff gets around that: holding the tilt error under a fifth of a
        /// degree needs a filter slow enough to lag every real movement by a third of
        /// a second. Damping the tilt on its own costs nothing instead, because there
        /// is almost nothing there to follow — a marker lying on a table does not
        /// tilt, and the reading that says it does is noise.
        /// </para>
        /// <para>
        /// The correction is the minimal rotation from the marker's up-axis onto the
        /// smoothed one, which by construction adds no turn about that axis. So the
        /// turn and the translation keep the cutoff the rest of the pose gets and
        /// stay exactly as responsive as they were.
        /// </para>
        /// </summary>
        private Quaternion Upright(Quaternion rotation, float cutoff, float dt)
        {
            Vector3 rawUp = rotation * Vector3.up;
            if (!hasUp) { stableUp = rawUp; hasUp = true; }

            stableUp = Vector3.Slerp(stableUp, rawUp,
                Alpha(Mathf.Lerp(cutoff, UprightCutoff, upright), dt)).normalized;

            // Opposite axes have no one minimal rotation between them. Leave the pose
            // alone for the frame rather than pick a direction at random.
            if (Vector3.Dot(stableUp, rawUp) < -0.99f) return rotation;
            return Quaternion.FromToRotation(rawUp, stableUp) * rotation;
        }

        /// <summary>
        /// How fast the top of the content is travelling, in content heights per
        /// second. Rotation and translation land in the same unit here: a radian of
        /// marker rotation sweeps the tip through one content height, which is why
        /// the angular term needs no scaling and the linear one is divided by the
        /// height.
        /// <para>
        /// Velocity of the raw target, not of what we are showing: the filtered pose
        /// lags by construction, so measuring its speed would feed the filter its own
        /// delay and it would never open up.
        /// </para>
        /// </summary>
        private float TipSpeed(float contentHeight)
        {
            float linear = Mathf.Max(velocityFast.magnitude, velocitySlow.magnitude) / contentHeight;
            float angular = Mathf.Max(angularVelocityFast.magnitude, angularVelocitySlow.magnitude) * Mathf.Deg2Rad;
            return linear + angular;
        }

        /// <summary>
        /// Follows the quiet level of the speed reading, so the gate below which
        /// nothing counts as movement is measured on the spot instead of guessed from
        /// a slider. Fast downwards and slow upwards: the floor has to settle on the
        /// noise, and a gesture must not drag it up along with it.
        /// </summary>
        private void UpdateNoiseFloor(float tipSpeed, float dt)
        {
            if (!hasNoiseFloor)
            {
                noiseFloor = Mathf.Min(tipSpeed, MaxNoiseFloor);
                hasNoiseFloor = true;
                return;
            }

            float rate = tipSpeed < noiseFloor ? NoiseFloorFallRate : NoiseFloorRiseRate;
            noiseFloor = Mathf.Lerp(noiseFloor, tipSpeed, 1f - Mathf.Exp(-rate * dt));
            noiseFloor = Mathf.Clamp(noiseFloor, 0f, MaxNoiseFloor);
        }

        /// <summary>
        /// Recomputes the signed velocity from the newest tracker sample, over the
        /// time since the previous one rather than one render frame.
        /// </summary>
        private void UpdateVelocity(Vector3 position, Quaternion rotation)
        {
            float sampleDt = Mathf.Max(sinceSample, 0.0001f);
            // What the ceiling is built on, so it follows the camera's real rate
            // instead of an assumed 30 Hz. Clamped either side of anything plausible,
            // so one late frame cannot move it far.
            sampleInterval = Mathf.Lerp(sampleInterval, Mathf.Clamp(sampleDt, 1f / 240f, 0.2f), 0.1f);

            Vector3 rawVelocity = (position - sampledPosition) / sampleDt;

            Quaternion delta = rotation * Quaternion.Inverse(sampledRotation);
            delta.ToAngleAxis(out float angle, out Vector3 axis);
            if (float.IsNaN(axis.x) || axis.sqrMagnitude < 1e-8f) { angle = 0f; axis = Vector3.up; }
            if (angle > 180f) angle -= 360f;   // shortest way round, and keeps the sign
            Vector3 rawAngularVelocity = axis.normalized * (angle / sampleDt);

            float attack = Alpha(AttackCutoff, sampleDt);
            float release = Alpha(ReleaseCutoff, sampleDt);
            velocityFast = Vector3.Lerp(velocityFast, rawVelocity, attack);
            velocitySlow = Vector3.Lerp(velocitySlow, rawVelocity, release);
            angularVelocityFast = Vector3.Lerp(angularVelocityFast, rawAngularVelocity, attack);
            angularVelocitySlow = Vector3.Lerp(angularVelocitySlow, rawAngularVelocity, release);

            sampledPosition = position;
            sampledRotation = rotation;
            sinceSample = 0f;
        }

        /// <summary>
        /// Takes the marker's pose as it is and starts the settling window. The filter
        /// has no history worth keeping at this point: the velocity it measured before
        /// the target was lost describes a movement that is over. The noise floor is
        /// kept, because that is a property of the tracker and the room rather than of
        /// this particular lock.
        /// </summary>
        private void Acquire(Vector3 position, Quaternion rotation)
        {
            sinceAcquired = 0f;
            shownPosition = sampledPosition = position;
            shownRotation = sampledRotation = rotation;
            velocityFast = velocitySlow = angularVelocityFast = angularVelocitySlow = Vector3.zero;
            sinceSample = 0f;
            hasPose = true;
            isMoving = false;
            stillTimer = 0f;
            stableUp = rotation * Vector3.up;
            hasUp = true;
            transform.SetPositionAndRotation(position, rotation);
        }

        private void LogMeasurements(float dt, float tipSpeed, float cutoff, Quaternion rawRotation)
        {
            sinceLog += dt;
            if (sinceLog < 1f) return;
            sinceLog = 0f;
            // The tilt figure is the useful one: it is how far the marker's up-axis
            // is off the one the content stands on, in degrees, and multiplied by the
            // height of the content it is most of what the shake ever was.
            float tilt = Vector3.Angle(rawRotation * Vector3.up, stableUp);
            Debug.Log(string.Format(
                "[Tracking] Stabilizer | tip {0:0.000} heights/s (noise floor {1:0.000}) | " +
                "cutoff {2:0.00} of {3:0.00} Hz max | tilt removed {4:0.00} deg | tracker {5:0.0} Hz",
                tipSpeed, noiseFloor, cutoff, Ceiling, tilt, 1f / Mathf.Max(0.001f, sampleInterval)));
        }

        /// <summary>
        /// Blend factor of a one-pole low-pass with the given cutoff, for this
        /// frame's delta time — so the amount of smoothing does not change with the
        /// frame rate.
        /// </summary>
        private static float Alpha(float cutoffHz, float dt)
        {
            float tau = 1f / (2f * Mathf.PI * Mathf.Max(0.01f, cutoffHz));
            return dt / (dt + tau);
        }
    }
}
