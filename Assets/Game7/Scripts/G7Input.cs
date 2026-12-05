using UnityEngine;
using UnityEngine.InputSystem;

namespace Game7
{
    /// <summary>
    /// Quest 3 controller + keyboard bindings, created in code so nothing needs setting up.
    ///   Right A / Space   play, pause (bullet time)       Right B / C   speed 1x, 0.5x, 0.25x
    ///   Left Y / X key    next seat                         Left X / Z    previous seat
    ///   Right stick click / R   restart                     Left stick click / V   tabletop (MR) mode
    ///   Left menu / H     show or hide help                 Keys 1-7      jump to a seat
    /// </summary>
    public static class G7Input
    {
        static bool ready;
        static InputAction play, speed, next, prev, restart, diorama, help, move, turn;

        static InputAction Btn(string name, params string[] bindings)
        {
            InputAction a = new InputAction("G7 " + name, InputActionType.Button);
            foreach (string b in bindings) a.AddBinding(b);
            a.Enable();
            return a;
        }

        // The Mixed Reality template turns off "domain reload" for faster Play mode, so static
        // fields survive between Play sessions. Reset them every time Play starts.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            foreach (InputAction a in new[] { play, speed, next, prev, restart, diorama, help, move, turn })
                if (a != null) { a.Disable(); a.Dispose(); }
            play = speed = next = prev = restart = diorama = help = move = turn = null;
            ready = false;
        }

        static void Init()
        {
            if (ready && play != null && play.enabled) return;
            ready = true;
            play = Btn("Play", "<XRController>{RightHand}/{PrimaryButton}", "<Keyboard>/space");
            speed = Btn("Speed", "<XRController>{RightHand}/{SecondaryButton}", "<Keyboard>/c");
            next = Btn("Next Seat", "<XRController>{LeftHand}/{SecondaryButton}", "<Keyboard>/x");
            prev = Btn("Prev Seat", "<XRController>{LeftHand}/{PrimaryButton}", "<Keyboard>/z");
            restart = Btn("Restart", "<XRController>{RightHand}/{Primary2DAxisClick}", "<Keyboard>/r");
            diorama = Btn("Tabletop", "<XRController>{LeftHand}/{Primary2DAxisClick}", "<Keyboard>/v");
            help = Btn("Help", "<XRController>{LeftHand}/{MenuButton}", "<Keyboard>/h");
            move = new InputAction("G7 Move", InputActionType.Value, "<XRController>{LeftHand}/{Primary2DAxis}", expectedControlType: "Vector2");
            move.Enable();
            turn = new InputAction("G7 Turn", InputActionType.Value, "<XRController>{RightHand}/{Primary2DAxis}", expectedControlType: "Vector2");
            turn.Enable();
        }

        public static bool PlayPause { get { Init(); return play.WasPressedThisFrame(); } }
        public static bool Speed { get { Init(); return speed.WasPressedThisFrame(); } }
        public static bool NextSeat { get { Init(); return next.WasPressedThisFrame(); } }
        public static bool PrevSeat { get { Init(); return prev.WasPressedThisFrame(); } }
        public static bool Restart { get { Init(); return restart.WasPressedThisFrame(); } }
        public static bool Tabletop { get { Init(); return diorama.WasPressedThisFrame(); } }
        public static bool Help { get { Init(); return help.WasPressedThisFrame(); } }
        public static Vector2 Move { get { Init(); return move.ReadValue<Vector2>(); } }
        public static Vector2 Turn { get { Init(); return turn.ReadValue<Vector2>(); } }

        /// <summary>Returns 0-6 if a number key 1-7 was pressed this frame, else -1.</summary>
        public static int SeatKey()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null) return -1;
            for (int i = 0; i < 9; i++)
                if (kb[(Key)((int)Key.Digit1 + i)].wasPressedThisFrame) return i;
            return -1;
        }

        /// <summary>Arrow keys for testing on a laptop without a headset (x = turn, y = walk).</summary>
        public static Vector2 DesktopArrows()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null) return Vector2.zero;
            float x = (kb.rightArrowKey.isPressed ? 1 : 0) - (kb.leftArrowKey.isPressed ? 1 : 0);
            float y = (kb.upArrowKey.isPressed ? 1 : 0) - (kb.downArrowKey.isPressed ? 1 : 0);
            return new Vector2(x, y);
        }
    }
}
