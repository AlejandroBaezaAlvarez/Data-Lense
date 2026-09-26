using System;
using UnityEngine;
using Vuforia;

namespace DataLense.Tracking
{
    [RequireComponent(typeof(ObserverBehaviour))]
    public class VuforiaTrackingProvider : MonoBehaviour, ITrackingTarget
    {
        private ObserverBehaviour observer;
        private bool isTracked = false;
        private Status lastStatus = Status.NO_POSE;

        public bool IsTracked => isTracked;
        public bool IsExtended => lastStatus == Status.EXTENDED_TRACKED;
        public Vector3 Position => transform.position;
        public Quaternion Rotation => transform.rotation;
        public Pose Pose => new Pose(transform.position, transform.rotation);

        public event Action<bool> OnTrackingChanged;

        private void Awake()
        {
            observer = GetComponent<ObserverBehaviour>();
            if (observer != null)
            {
                try
                {
                    observer.OnTargetStatusChanged += HandleTargetStatusChanged;
                    isTracked = IsVisible(observer.TargetStatus.Status);
                    Debug.Log("[Tracking] Vuforia Provider Initialized on " + gameObject.name + " (Initial Tracked: " + isTracked + ")");
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[Tracking] Vuforia not available in this build: " + e.Message);
                    observer = null; // Se desactiva solo, ArUco toma el control
                }
            }
            else
            {
                Debug.LogWarning("[Tracking] Vuforia Provider could not find ObserverBehaviour on " + gameObject.name);
            }
        }

        private void OnEnable()
        {
            if (observer == null) observer = GetComponent<ObserverBehaviour>();
            if (observer != null)
            {
                try
                {
                    bool current = IsVisible(observer.TargetStatus.Status);
                    if (isTracked != current)
                    {
                        isTracked = current;
                        Debug.Log("[Tracking] Vuforia Provider OnEnable status synced: " + isTracked);
                        OnTrackingChanged?.Invoke(isTracked);
                    }
                }
                catch (Exception) { }
            }
        }

        private void OnDestroy()
        {
            if (observer != null)
            {
                try
                {
                    observer.OnTargetStatusChanged -= HandleTargetStatusChanged;
                }
                catch (Exception)
                {
                    // Ignore cleanup errors in builds without Vuforia
                }
            }
        }

        private void HandleTargetStatusChanged(ObserverBehaviour behaviour, TargetStatus targetStatus)
        {
            // EXTENDED_TRACKED counts as visible, so a target that drops out of real
            // detection and falls back to the device tracker used to change nothing
            // here and say nothing in the log — while the pose it feeds is far noisier
            // than a target the camera can actually see. Log every status change, not
            // only the visible/not-visible ones.
            if (targetStatus.Status != lastStatus)
            {
                Debug.Log("[Tracking] Vuforia status: " + lastStatus + " -> " + targetStatus.Status +
                          " (" + targetStatus.StatusInfo + ")");
                lastStatus = targetStatus.Status;
            }

            bool newTracked = IsVisible(targetStatus.Status);
            if (isTracked != newTracked)
            {
                isTracked = newTracked;
                if (isTracked)
                {
                    Debug.Log("[Tracking] Target TRACKED (Status: " + targetStatus.Status + ")");
                    Debug.Log("[Tracking] Position: " + Position);
                    Debug.Log("[Tracking] Rotation: " + Rotation.eulerAngles);
                }
                else
                {
                    Debug.Log("[Tracking] Target LOST (Status: " + targetStatus.Status + ")");
                }

                OnTrackingChanged?.Invoke(isTracked);
            }
        }

        private static bool IsVisible(Status status) =>
            status == Status.TRACKED || status == Status.EXTENDED_TRACKED;
    }
}

