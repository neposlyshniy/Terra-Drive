using System;
using UnityEngine;

namespace TerraDrive.VR
{
    [Serializable]
    public sealed class DriverSeatLimits
    {
        public Vector3 minimum = new(-0.12f, -0.18f, -0.15f);
        public Vector3 maximum = new(0.12f, 0.10f, 0.20f);
        public bool Valid => Finite(minimum) && Finite(maximum) && minimum.x <= 0 && minimum.y <= 0 && minimum.z <= 0 &&
            maximum.x >= 0 && maximum.y >= 0 && maximum.z >= 0 && minimum.x >= -0.25f && minimum.y >= -0.3f &&
            minimum.z >= -0.3f && maximum.x <= 0.25f && maximum.y <= 0.3f && maximum.z <= 0.3f;

        public Vector3 Clamp(Vector3 v) => new(Mathf.Clamp(v.x, minimum.x, maximum.x), Mathf.Clamp(v.y, minimum.y,
            maximum.y), Mathf.Clamp(v.z, minimum.z, maximum.z));
        public static bool Finite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
    }

    public static class DriverSeatOffsetStore
    {
        [Serializable]
        private struct SavedOffset
        {
            public int version;
            public float x, y, z;
        }

        public static bool TryLoad(string key, DriverSeatLimits limits, out Vector3 offset, out string error)
        {
            offset = Vector3.zero;
            error = null;
            if (string.IsNullOrWhiteSpace(key) || limits == null || !limits.Valid)
            {
                error = "Invalid seat profile or limits.";
                return false;
            }
            if (!PlayerPrefs.HasKey(key))
            {
                return true;
            }

            try
            {
                var saved = JsonUtility.FromJson<SavedOffset>(PlayerPrefs.GetString(key));
                var value = new Vector3(saved.x, saved.y, saved.z);
                if (saved.version != 1 || !DriverSeatLimits.Finite(value))
                {
                    error = "Seat profile invalid; original seat retained.";
                    return false;
                }
                offset = limits.Clamp(value);
                return true;
            }
            catch (Exception exception)
            {
                error = "Seat profile: " + exception.Message;
                return false;
            }
        }

        public static bool Save(string key, DriverSeatLimits limits, Vector3 offset, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(key) || limits == null || !limits.Valid || !DriverSeatLimits.Finite(offset))
            {
                error = "Invalid seat profile or offset.";
                return false;
            }
            offset = limits.Clamp(offset);
            try
            {
                PlayerPrefs.SetString(key, JsonUtility.ToJson(new SavedOffset { version = 1, x = offset.x, y = offset.y,
                    z = offset.z }));
                PlayerPrefs.Save();
                return true;
            }
            catch (Exception exception)
            {
                error = "Could not save seat: " + exception.Message;
                return false;
            }
        }
    }
}
