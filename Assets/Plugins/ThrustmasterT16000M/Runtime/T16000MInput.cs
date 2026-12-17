using System;
using UnityEngine;

namespace ThrustmasterT16000M
{
    public enum T16000MButton
    {
        None = 0,
        Trigger = 1,
        Thumb = 2,
        HeadLeft = 3,
        HeadRight = 4,
        LeftBase5 = 5,
        LeftBase6 = 6,
        LeftBase7 = 7,
        LeftBase8 = 8,
        LeftBase9 = 9,
        LeftBase10 = 10,
        RightBase11 = 11,
        RightBase12 = 12,
        RightBase13 = 13,
        RightBase14 = 14,
        RightBase15 = 15,
        RightBase16 = 16,
    }

    public enum HatDirection
    {
        None = 0,
        Up,
        UpRight,
        Right,
        DownRight,
        Down,
        DownLeft,
        Left,
        UpLeft,
    }

    public static class T16000MInput
    {
        public const int VendorId = 0x044F;
        public const int ProductId = 0xB10A;
        public const int ButtonCount = 16;
        private static readonly bool[] _level = new bool[ButtonCount + 1];
        private static readonly bool[] _down = new bool[ButtonCount + 1];
        private static readonly bool[] _up = new bool[ButtonCount + 1];
        public static float StickDeadzone = 0.05f;
        public static float TwistDeadzone = 0.10f;
        public static bool InvertStickY = false;
        public static bool InvertThrottle = false;
        public static bool AcceptAnyJoystick = false;
        public static bool IsConnected { get; private set; }
        public static string DeviceName { get; private set; } = string.Empty;
        public static float StickX { get; private set; }
        public static float LongitudinalRaw { get; internal set; }
        public static float StickY { get; private set; }
        public static float Twist { get; private set; }
        public static float Throttle { get; private set; }
        public static HatDirection Hat { get; private set; }
        public static Vector2 HatVector { get; private set; }

        public static event Action OnConnected;
        public static event Action OnDisconnected;
        public static event Action<int> OnButtonDown;
        public static event Action<int> OnButtonUp;
        public static bool GetButton(int number) => IsValid(number) && _level[number];
        public static bool GetButtonDown(int number) => IsValid(number) && _down[number];
        public static bool GetButtonUp(int number) => IsValid(number) && _up[number];
        public static bool GetButton(T16000MButton button) => GetButton((int)button);
        public static bool GetButtonDown(T16000MButton button) => GetButtonDown((int)button);
        public static bool GetButtonUp(T16000MButton button) => GetButtonUp((int)button);
        public static int GetAnyButtonDown()
        {
            for (int i = 1; i <= ButtonCount; i++)
            {
                if (_down[i])
                {
                    return i;
                }
            }
            return 0;
        }

        private static bool IsValid(int number) => number >= 1 && number <= ButtonCount;
        internal static void SetButton(int number, bool level, bool pressedThisFrame, bool releasedThisFrame)
        {
            if (!IsValid(number))
            {
                return;
            }

            bool previous = _level[number];
            bool down = pressedThisFrame || (level && !previous);
            bool up = releasedThisFrame || (previous && !level);
            _level[number] = level;
            _down[number] = down;
            _up[number] = up;
            if (down)
            {
                OnButtonDown?.Invoke(number);
            }
            if (up)
            {
                OnButtonUp?.Invoke(number);
            }
        }

        internal static void SetAxes(float stickX, float stickY, float twist, float throttle)
        {
            StickX = stickX;
            StickY = stickY;
            Twist = twist;
            Throttle = throttle;
        }

        internal static void SetHat(Vector2 vector)
        {
            int x = vector.x > 0.5f ? 1 : vector.x < -0.5f ? -1 : 0;
            int y = vector.y > 0.5f ? 1 : vector.y < -0.5f ? -1 : 0;
            HatVector = new Vector2(x, y);
            Hat = ToDirection(x, y);
        }

        internal static void SetConnected(bool connected, string deviceName)
        {
            if (IsConnected == connected)
            {
                return;
            }
            IsConnected = connected;
            DeviceName = connected ? deviceName : string.Empty;
            if (connected)
            {
                OnConnected?.Invoke();
            }
            else
            {
                Reset();
                OnDisconnected?.Invoke();
            }
        }

        private static void Reset()
        {
            for (int i = 1; i <= ButtonCount; i++)
            {
                _up[i] = _level[i];
                _down[i] = false;
                if (_level[i])
                {
                    _level[i] = false;
                    OnButtonUp?.Invoke(i);
                }
            }
            StickX = StickY = Twist = Throttle = LongitudinalRaw = 0f;
            Hat = HatDirection.None;
            HatVector = Vector2.zero;
        }

        private static HatDirection ToDirection(int x, int y)
        {
            if (y > 0)
            {
                return x > 0 ? HatDirection.UpRight : x < 0 ? HatDirection.UpLeft : HatDirection.Up;
            }
            if (y < 0)
            {
                return x > 0 ? HatDirection.DownRight : x < 0 ? HatDirection.DownLeft : HatDirection.Down;
            }
            return x > 0 ? HatDirection.Right : x < 0 ? HatDirection.Left : HatDirection.None;
        }
    }
}
