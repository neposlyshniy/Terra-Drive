using System;
using mozaAPI;

namespace MOZA
{
    public static class MozaWheelInput
    {
        public const int MaxButtons = 128;
        public const int SelectorCount = 5;
        private static readonly bool[] _level = new bool[MaxButtons];
        private static readonly bool[] _down = new bool[MaxButtons];
        private static readonly bool[] _up = new bool[MaxButtons];
        private static readonly int[] _pressCount = new int[MaxButtons];
        private static readonly int[] _selectors = new int[SelectorCount];
        public static bool IsConnected { get; private set; }

        public static event Action OnConnected;
        public static event Action OnDisconnected;
        public static ERRORCODE LastError { get; private set; } = ERRORCODE.NOINSTALLSDK;
        public static HIDData RawData { get; private set; }
        public static float Steering { get; private set; }
        public static float SteeringAngleDegrees { get; private set; }
        public static float SteeringRangeDegrees { get; private set; } = 900f;
        public static float SteeringVelocity { get; private set; }
        public static float SteeringAcceleration { get; private set; }
        public static short SteeringAxisRaw { get; private set; }
        public static float Throttle { get; private set; }
        public static float Brake { get; private set; }
        public static float Clutch { get; private set; }
        public static float HandbrakeAxis { get; private set; }
        public static bool Handbrake { get; private set; }
        public static int Gear { get; private set; }
        public static float ClutchPaddle { get; private set; }
        public static float ClutchPaddleLeft { get; private set; }
        public static float ClutchPaddleRight { get; private set; }
        public static MozaDirection LeftRocker { get; private set; }
        public static MozaDirection RightRocker { get; private set; }
        public static int LeftKnobDelta { get; private set; }
        public static int RightKnobDelta { get; private set; }
        public static int LeftKnobPosition { get; private set; }
        public static int RightKnobPosition { get; private set; }

        public static int GetSelector(int index) => index >= 0 && index < SelectorCount ? _selectors[index] : 0;
        public static event Action<int> OnButtonDown;
        public static event Action<int> OnButtonUp;
        public static bool GetButton(int number) => IsValid(number) && _level[number];
        public static bool GetButtonDown(int number) => IsValid(number) && _down[number];
        public static bool GetButtonUp(int number) => IsValid(number) && _up[number];
        public static int GetPressCount(int number) => IsValid(number) ? _pressCount[number] : 0;
        public static bool GetButton(MozaButton button) => GetButton((int)button);
        public static bool GetButtonDown(MozaButton button) => GetButtonDown((int)button);
        public static bool GetButtonUp(MozaButton button) => GetButtonUp((int)button);
        public static int GetPressCount(MozaButton button) => GetPressCount((int)button);
        public static int GetAnyButtonDown()
        {
            for (int i = 1; i < MaxButtons; i++)
            {
                if (_down[i])
                {
                    return i;
                }
            }
            return 0;
        }

        private static bool IsValid(int number) => number > 0 && number < MaxButtons;
        internal static void BeginFrame(HIDData raw)
        {
            RawData = raw;
            Array.Clear(_down, 0, MaxButtons);
            Array.Clear(_up, 0, MaxButtons);
            Array.Clear(_pressCount, 0, MaxButtons);
            LeftKnobDelta = 0;
            RightKnobDelta = 0;
        }

        internal static void SetButton(int number, bool level, int presses, int releases)
        {
            if (!IsValid(number))
            {
                return;
            }

            bool previous = _level[number];
            bool down = presses > 0 || (level && !previous);
            bool up = releases > 0 || (previous && !level);
            _level[number] = level;
            _down[number] = down;
            _up[number] = up;
            _pressCount[number] = Math.Max(presses, down ? 1 : 0);
            if (down)
            {
                OnButtonDown?.Invoke(number);
            }
            if (up)
            {
                OnButtonUp?.Invoke(number);
            }
        }

        internal static void SetSteering(float normalized, float angleDegrees, float rangeDegrees, float velocity,
            float acceleration, short raw)
        {
            Steering = normalized;
            SteeringAngleDegrees = angleDegrees;
            SteeringVelocity = velocity;
            SteeringAcceleration = acceleration;
            SteeringAxisRaw = raw;
            if (rangeDegrees > 0f)
            {
                SteeringRangeDegrees = rangeDegrees;
            }
        }

        internal static void SetPedals(float throttle, float brake, float clutch, float handbrakeAxis, bool handbrake,
            int gear)
        {
            Throttle = throttle;
            Brake = brake;
            Clutch = clutch;
            HandbrakeAxis = handbrakeAxis;
            Handbrake = handbrake;
            Gear = gear;
        }

        internal static void SetClutchPaddles(float combined, float left, float right)
        {
            ClutchPaddle = combined;
            ClutchPaddleLeft = left;
            ClutchPaddleRight = right;
        }

        internal static void SetRockers(MozaDirection left, MozaDirection right)
        {
            LeftRocker = left;
            RightRocker = right;
        }

        internal static void SetKnobs(int leftDelta, int rightDelta)
        {
            LeftKnobDelta = leftDelta;
            RightKnobDelta = rightDelta;
            LeftKnobPosition += leftDelta;
            RightKnobPosition += rightDelta;
        }

        internal static void SetSelector(int index, int value)
        {
            if (index >= 0 && index < SelectorCount)
            {
                _selectors[index] = value;
            }
        }

        internal static void SetError(ERRORCODE error) => LastError = error;
        internal static void SetConnected(bool connected)
        {
            if (IsConnected == connected)
            {
                return;
            }
            IsConnected = connected;
            if (connected)
            {
                OnConnected?.Invoke();
                return;
            }
            Reset();
            OnDisconnected?.Invoke();
        }

        private static void Reset()
        {
            for (int i = 0; i < MaxButtons; i++)
            {
                _down[i] = false;
                _pressCount[i] = 0;
                _up[i] = _level[i];
                if (_level[i])
                {
                    _level[i] = false;
                    OnButtonUp?.Invoke(i);
                }
            }
            Array.Clear(_selectors, 0, SelectorCount);
            RawData = default;
            Steering = SteeringAngleDegrees = SteeringVelocity = SteeringAcceleration = 0f;
            SteeringAxisRaw = 0;
            Throttle = Brake = Clutch = HandbrakeAxis = 0f;
            Handbrake = false;
            Gear = 0;
            ClutchPaddle = ClutchPaddleLeft = ClutchPaddleRight = 0f;
            LeftRocker = RightRocker = MozaDirection.None;
            LeftKnobDelta = RightKnobDelta = 0;
        }
    }
}
