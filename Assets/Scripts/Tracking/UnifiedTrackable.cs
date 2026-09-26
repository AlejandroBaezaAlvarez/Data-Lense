using System;
using UnityEngine;

namespace DataLense.Tracking
{
    public class UnifiedTrackable : MonoBehaviour
    {
        [Header("Provider Configuration")]
        [SerializeField] private VuforiaTrackingProvider vuforiaProvider;
        [SerializeField] private ArUcoTrackingProvider arUcoProvider;

        private ITrackingTarget activeProvider;
        private bool isTracked = false;

        public bool IsTracked => isTracked;
        public bool IsDegraded => activeProvider is VuforiaTrackingProvider v && v.IsExtended;
        public ITrackingTarget ActiveProvider => activeProvider;
        public Vector3 Position => activeProvider != null ? activeProvider.Position : transform.position;
        public Quaternion Rotation => activeProvider != null ? activeProvider.Rotation : transform.rotation;
        public Pose Pose => activeProvider != null ? activeProvider.Pose : new Pose(transform.position, transform.rotation);

        public event Action<bool> OnTrackingChanged;

        private void Awake()
        {
            SetupProvider();
        }

        private void OnEnable()
        {
            if (activeProvider == null)
            {
                SetupProvider();
            }

            if (activeProvider != null)
            {
                activeProvider.OnTrackingChanged += HandleTrackingChanged;
                HandleTrackingChanged(activeProvider.IsTracked);
            }
        }

        private void OnDisable()
        {
            if (activeProvider != null)
            {
                activeProvider.OnTrackingChanged -= HandleTrackingChanged;
            }
            if (isTracked)
            {
                isTracked = false;
                Debug.Log("[Tracking] UnifiedTrackable state changed: FALSE (Disabled)");
                OnTrackingChanged?.Invoke(false);
            }
        }

        public void SetupProvider()
        {
            if (vuforiaProvider == null) vuforiaProvider = GetComponent<VuforiaTrackingProvider>();
            if (arUcoProvider == null) arUcoProvider = GetComponent<ArUcoTrackingProvider>();

#if UNITY_EDITOR || UNITY_ANDROID || UNITY_IOS
            activeProvider = vuforiaProvider != null ? (ITrackingTarget)vuforiaProvider : arUcoProvider;
#else
            activeProvider = arUcoProvider != null ? (ITrackingTarget)arUcoProvider : vuforiaProvider;
#endif

            if (activeProvider != null)
            {
                isTracked = activeProvider.IsTracked;
                Debug.Log("[Tracking] UnifiedTrackable initialized with provider: " + activeProvider.GetType().Name + " (Initial Tracked: " + isTracked + ")");
            }
            else
            {
                Debug.LogWarning("[Tracking] UnifiedTrackable: No tracking provider found on " + gameObject.name);
            }
        }

        private void HandleTrackingChanged(bool tracked)
        {
            if (isTracked != tracked)
            {
                isTracked = tracked;
                Debug.Log("[Tracking] UnifiedTrackable state changed: " + (isTracked ? "TRUE" : "FALSE"));
                OnTrackingChanged?.Invoke(isTracked);
            }
        }
    }
}

