using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace SPZRuntimeViewer
{
    /// <summary>Free-fly camera with on-screen move/look sticks and vertical controls.</summary>
    [RequireComponent(typeof(Camera))]
    public sealed class SPZCameraController : MonoBehaviour
    {
        [SerializeField, Min(0.05f)] float moveSpeed = 1.5f;
        [SerializeField, Min(1f)] float lookSpeed = 110f;
        [SerializeField, Min(0.01f)] float mouseSensitivity = 0.18f;
        [SerializeField] float minPitch = -85f;
        [SerializeField] float maxPitch = 85f;

        const string MoveSpeedPreferenceKey = "SPZRuntimeViewer.MoveSpeedMultiplier";
        const float MinMoveSpeedMultiplier = 1f;
        const float MaxMoveSpeedMultiplier = 5f;
        const int NoFinger = -1;
        const float StickRadiusFraction = 0.16f;
        int moveFingerId = NoFinger;
        int lookFingerId = NoFinger;
        int upFingerId = NoFinger;
        int downFingerId = NoFinger;
        Vector2 moveStick;
        Vector2 lookStick;
        Vector2 mouseLookPosition;
        float yaw;
        float pitch;
        float framedDistance = 3f;
        float moveSpeedMultiplier = 1f;
        Texture2D baseTexture;
        Texture2D knobTexture;
        Texture2D buttonTexture;
        Texture2D pressedButtonTexture;
        GUIStyle stickLabelStyle;
        GUIStyle buttonLabelStyle;

        void Awake()
        {
            moveSpeedMultiplier = Mathf.Clamp(PlayerPrefs.GetFloat(MoveSpeedPreferenceKey, 1f),
                MinMoveSpeedMultiplier, MaxMoveSpeedMultiplier);
            baseTexture = CreateStickTexture(false);
            knobTexture = CreateStickTexture(true);
            buttonTexture = CreateButtonTexture(false);
            pressedButtonTexture = CreateButtonTexture(true);
            ApplyRotation();
        }

        void Update()
        {
            ReadTouchSticks();
            ReadMouseLook();
            ReadKeyboardAndMove();
            ApplyRotation();
        }

        void ReadTouchSticks()
        {
            Touchscreen touchscreen = Touchscreen.current;
            if (touchscreen == null)
            {
                moveFingerId = lookFingerId = upFingerId = downFingerId = NoFinger;
                moveStick = lookStick = Vector2.zero;
                return;
            }

            foreach (TouchControl touch in touchscreen.touches)
            {
                int fingerId = touch.touchId.ReadValue();
                UnityEngine.InputSystem.TouchPhase phase = touch.phase.ReadValue();
                Vector2 position = touch.position.ReadValue();

                if (phase == UnityEngine.InputSystem.TouchPhase.Began)
                {
                    float buttonHitRadius = VerticalButtonRadius * 1.25f;
                    if (upFingerId == NoFinger && Vector2.Distance(position, UpButtonCenter) <= buttonHitRadius)
                        upFingerId = fingerId;
                    else if (downFingerId == NoFinger && Vector2.Distance(position, DownButtonCenter) <= buttonHitRadius)
                        downFingerId = fingerId;
                    else if (!SPZRuntimeLoader.IsPointerOverControls(position))
                    {
                        float radius = StickRadius;
                        if (moveFingerId == NoFinger && position.x < Screen.width * 0.5f &&
                            Vector2.Distance(position, MoveStickCenter) <= radius * 1.9f)
                            moveFingerId = fingerId;
                        else if (lookFingerId == NoFinger && position.x >= Screen.width * 0.5f &&
                                 Vector2.Distance(position, LookStickCenter) <= radius * 1.9f)
                            lookFingerId = fingerId;
                    }
                }

                if (fingerId == upFingerId && (phase == UnityEngine.InputSystem.TouchPhase.Ended ||
                    phase == UnityEngine.InputSystem.TouchPhase.Canceled || !touch.press.isPressed))
                    upFingerId = NoFinger;
                if (fingerId == downFingerId && (phase == UnityEngine.InputSystem.TouchPhase.Ended ||
                    phase == UnityEngine.InputSystem.TouchPhase.Canceled || !touch.press.isPressed))
                    downFingerId = NoFinger;

                if (fingerId == moveFingerId)
                {
                    if (phase == UnityEngine.InputSystem.TouchPhase.Ended || phase == UnityEngine.InputSystem.TouchPhase.Canceled || !touch.press.isPressed)
                    {
                        moveFingerId = NoFinger;
                        moveStick = Vector2.zero;
                    }
                    else
                    {
                        moveStick = Vector2.ClampMagnitude((position - MoveStickCenter) / (StickRadius * 0.9f), 1f);
                    }
                }

                if (fingerId == lookFingerId)
                {
                    if (phase == UnityEngine.InputSystem.TouchPhase.Ended || phase == UnityEngine.InputSystem.TouchPhase.Canceled || !touch.press.isPressed)
                    {
                        lookFingerId = NoFinger;
                        lookStick = Vector2.zero;
                    }
                    else
                    {
                        lookStick = Vector2.ClampMagnitude((position - LookStickCenter) / (StickRadius * 0.9f), 1f);
                    }
                }
            }

            yaw += lookStick.x * lookSpeed * Time.unscaledDeltaTime;
            pitch = Mathf.Clamp(pitch - lookStick.y * lookSpeed * Time.unscaledDeltaTime, minPitch, maxPitch);
        }

        void ReadMouseLook()
        {
            Mouse mouse = Mouse.current;
            if (mouse == null)
                return;

            Vector2 pointer = mouse.position.ReadValue();
            bool canLook = pointer.y > Screen.height * 0.35f && !SPZRuntimeLoader.IsPointerOverControls(pointer);
            if (!canLook)
                mouseLookPosition = Vector2.zero;
            if (mouse.rightButton.wasPressedThisFrame && canLook)
                mouseLookPosition = pointer;
            if (mouse.rightButton.isPressed && canLook)
            {
                if (mouseLookPosition != Vector2.zero)
                    ApplyLookDelta(pointer - mouseLookPosition);
                mouseLookPosition = pointer;
            }
            else if (mouse.rightButton.wasReleasedThisFrame)
            {
                mouseLookPosition = Vector2.zero;
            }
        }

        void ReadKeyboardAndMove()
        {
            Vector2 keyboardMove = Vector2.zero;
            float verticalMove = 0f;
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null)
            {
                if (keyboard.aKey.isPressed) keyboardMove.x -= 1f;
                if (keyboard.dKey.isPressed) keyboardMove.x += 1f;
                if (keyboard.sKey.isPressed) keyboardMove.y -= 1f;
                if (keyboard.wKey.isPressed) keyboardMove.y += 1f;
                if (keyboard.qKey.isPressed) verticalMove -= 1f;
                if (keyboard.eKey.isPressed) verticalMove += 1f;
            }
            if (upFingerId != NoFinger) verticalMove += 1f;
            if (downFingerId != NoFinger) verticalMove -= 1f;
            verticalMove = Mathf.Clamp(verticalMove, -1f, 1f);

            Vector2 input = Vector2.ClampMagnitude(moveStick + keyboardMove, 1f);
            Quaternion yawRotation = Quaternion.Euler(0f, yaw, 0f);
            Vector3 planarMove = yawRotation * new Vector3(input.x, 0f, input.y);
            Vector3 vertical = Vector3.up * verticalMove;
            transform.position += (planarMove + vertical) * moveSpeed * moveSpeedMultiplier * Time.unscaledDeltaTime;
        }

        public float MoveSpeedMultiplier => moveSpeedMultiplier;

        public void ApplyMoveSpeedMultiplier(float multiplier)
        {
            moveSpeedMultiplier = Mathf.Clamp(multiplier, MinMoveSpeedMultiplier, MaxMoveSpeedMultiplier);
            PlayerPrefs.SetFloat(MoveSpeedPreferenceKey, moveSpeedMultiplier);
            PlayerPrefs.Save();
        }

        void ApplyLookDelta(Vector2 delta)
        {
            yaw += delta.x * mouseSensitivity;
            pitch = Mathf.Clamp(pitch - delta.y * mouseSensitivity, minPitch, maxPitch);
        }

        public void FrameBounds(Bounds bounds)
        {
            framedDistance = Mathf.Max(bounds.extents.magnitude * 2.4f, 0.5f);
            yaw = 0f;
            pitch = 0f;
            transform.position = new Vector3(0f, 0f, -framedDistance);
            moveStick = lookStick = Vector2.zero;
            moveFingerId = lookFingerId = upFingerId = downFingerId = NoFinger;
            ApplyRotation();
        }

        public void ResetView()
        {
            yaw = pitch = 0f;
            transform.position = new Vector3(0f, 0f, -framedDistance);
            moveStick = lookStick = Vector2.zero;
            moveFingerId = lookFingerId = upFingerId = downFingerId = NoFinger;
            ApplyRotation();
        }

        void ApplyRotation()
        {
            transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
        }

        float StickRadius => Mathf.Clamp(Mathf.Min(Screen.width, Screen.height) * StickRadiusFraction, 44f, 100f);
        Vector2 MoveStickCenter => new Vector2(StickRadius + StickMargin, Screen.safeArea.yMin + StickRadius + StickMargin);
        Vector2 LookStickCenter => new Vector2(Screen.width - StickRadius - StickMargin, Screen.safeArea.yMin + StickRadius + StickMargin);
        float VerticalButtonRadius => Mathf.Clamp(StickRadius * 0.58f, 42f, 58f);
        float VerticalButtonGap => Mathf.Max(12f, StickRadius * 0.16f);
        Vector2 DownButtonCenter => new Vector2(Screen.width * 0.5f,
            Screen.safeArea.yMin + StickMargin + VerticalButtonRadius);
        Vector2 UpButtonCenter => DownButtonCenter + Vector2.up * (VerticalButtonRadius * 2f + VerticalButtonGap);
        float StickMargin => Mathf.Max(14f, Mathf.Min(Screen.width, Screen.height) * 0.045f);

        void OnGUI()
        {
            float radius = StickRadius;
            DrawStick(MoveStickCenter, moveFingerId == NoFinger ? Vector2.zero : moveStick, radius, "MOVE");
            DrawStick(LookStickCenter, lookFingerId == NoFinger ? Vector2.zero : lookStick, radius, "LOOK");
            DrawVerticalButton(UpButtonCenter, "UP", upFingerId != NoFinger);
            DrawVerticalButton(DownButtonCenter, "DOWN", downFingerId != NoFinger);
        }

        void DrawVerticalButton(Vector2 centerBottomLeft, string label, bool pressed)
        {
            float radius = VerticalButtonRadius;
            Vector2 center = new Vector2(centerBottomLeft.x, Screen.height - centerBottomLeft.y);
            Rect buttonRect = new Rect(center.x - radius, center.y - radius, radius * 2f, radius * 2f);
            Color previousColor = GUI.color;
            GUI.color = Color.white;
            GUI.DrawTexture(buttonRect, pressed ? pressedButtonTexture : buttonTexture);
            if (buttonLabelStyle == null)
            {
                buttonLabelStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontStyle = FontStyle.Bold,
                    wordWrap = true
                };
                buttonLabelStyle.normal.textColor = new Color(0.9f, 0.97f, 1f, 1f);
            }
            buttonLabelStyle.fontSize = Mathf.Clamp(Mathf.RoundToInt(radius * 0.3f), 16, 21);
            GUI.Label(buttonRect, label == "UP" ? "▲\nUP" : "▼\nDOWN", buttonLabelStyle);
            GUI.color = previousColor;
        }

        void DrawStick(Vector2 centerBottomLeft, Vector2 input, float radius, string label)
        {
            Vector2 center = new Vector2(centerBottomLeft.x, Screen.height - centerBottomLeft.y);
            Rect baseRect = new Rect(center.x - radius, center.y - radius, radius * 2f, radius * 2f);
            float knobRadius = radius * 0.34f;
            Vector2 knobCenter = center + new Vector2(input.x, -input.y) * radius * 0.55f;
            Rect knobRect = new Rect(knobCenter.x - knobRadius, knobCenter.y - knobRadius, knobRadius * 2f, knobRadius * 2f);

            Color previousColor = GUI.color;
            GUI.color = new Color(0.8f, 0.9f, 1f, 0.72f);
            GUI.DrawTexture(baseRect, baseTexture);
            GUI.color = new Color(0.85f, 0.94f, 1f, 0.94f);
            GUI.DrawTexture(knobRect, knobTexture);
            GUI.color = Color.white;
            if (stickLabelStyle == null)
            {
                stickLabelStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontStyle = FontStyle.Bold
                };
                stickLabelStyle.normal.textColor = new Color(0.88f, 0.94f, 1f, 0.92f);
            }
            stickLabelStyle.fontSize = Mathf.Clamp(Mathf.RoundToInt(radius * 0.28f), 11, 16);
            GUI.Label(new Rect(baseRect.x, baseRect.y - 22f, baseRect.width, 20f), label, stickLabelStyle);
            GUI.color = previousColor;
        }

        static Texture2D CreateStickTexture(bool knob)
        {
            const int size = 64;
            Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = knob ? "SPZ Stick Knob" : "SPZ Stick Base",
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear
            };
            Color[] pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float distance = Vector2.Distance(new Vector2(x, y), new Vector2(size * 0.5f, size * 0.5f)) / (size * 0.5f);
                float alpha = knob
                    ? (distance < 0.88f ? 0.55f : distance < 0.96f ? 0.95f : 0f)
                    : (distance < 0.82f ? 0.14f : distance < 0.9f ? 0.3f : distance < 0.96f ? 0.55f : 0f);
                pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
            }
            texture.SetPixels(pixels);
            texture.Apply(false, true);
            return texture;
        }

        static Texture2D CreateButtonTexture(bool pressed)
        {
            const int size = 64;
            Color fill = pressed ? new Color(0.12f, 0.55f, 0.78f, 0.92f) : new Color(0.08f, 0.22f, 0.31f, 0.86f);
            Color outline = pressed ? new Color(0.64f, 0.91f, 1f, 1f) : new Color(0.56f, 0.83f, 0.96f, 0.9f);
            Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = pressed ? "SPZ Vertical Button Pressed" : "SPZ Vertical Button",
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear
            };
            Color[] pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float distance = Vector2.Distance(new Vector2(x, y), new Vector2(size * 0.5f, size * 0.5f)) / (size * 0.5f);
                pixels[y * size + x] = distance <= 0.86f ? fill : distance <= 0.97f ? outline : Color.clear;
            }
            texture.SetPixels(pixels);
            texture.Apply(false, true);
            return texture;
        }

        void OnDestroy()
        {
            if (baseTexture != null) Destroy(baseTexture);
            if (knobTexture != null) Destroy(knobTexture);
            if (buttonTexture != null) Destroy(buttonTexture);
            if (pressedButtonTexture != null) Destroy(pressedButtonTexture);
        }
    }
}
