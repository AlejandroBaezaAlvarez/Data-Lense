using System;
using UnityEngine;

namespace DataLense.Tracking
{
    public interface ITrackingTarget
    {
        bool IsTracked { get; }
        Vector3 Position { get; }
        Quaternion Rotation { get; }
        Pose Pose { get; }
        event Action<bool> OnTrackingChanged;
    }
}
