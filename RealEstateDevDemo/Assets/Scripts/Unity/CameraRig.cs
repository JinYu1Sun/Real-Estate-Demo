using UnityEngine;
using UnityEngine.EventSystems;

namespace RealEstateDemo.Unity
{
    [RequireComponent(typeof(Camera))]
    public class CameraRig : MonoBehaviour
    {
        private Camera cam;
        private Vector3 target = Vector3.zero;
        private float yaw = 45f;
        private float pitch = 52f;
        private float distance = 620f;
        private int viewIndex = 1;
        public static readonly string[] ViewNames = { "俯视", "等轴", "低角", "街景" };
        public int CurrentViewIndex { get { return viewIndex; } }

        private void Awake()
        {
            cam = GetComponent<Camera>();
            cam.orthographic = false; cam.fieldOfView = 34f; cam.nearClipPlane = 1f; cam.farClipPlane = 9000f;
            cam.allowMSAA = true; cam.allowHDR = false;
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.55f, 0.67f, 0.73f);
            Apply();
        }

        private void Update()
        {
            bool overUI = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            float dt = Time.deltaTime;
            float pan = distance * 0.45f * dt;
            var right = Quaternion.Euler(0, yaw, 0) * Vector3.right;
            var forward = Quaternion.Euler(0, yaw, 0) * Vector3.forward;
            if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) target += forward * pan;
            if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) target -= forward * pan;
            if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) target -= right * pan;
            if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) target += right * pan;
            if (Input.GetKey(KeyCode.Q)) yaw -= 70f * dt;
            if (Input.GetKey(KeyCode.E)) yaw += 70f * dt;
            if (Input.GetKeyDown(KeyCode.Alpha1) || Input.GetKeyDown(KeyCode.Keypad1)) SetViewPreset(0);
            if (Input.GetKeyDown(KeyCode.Alpha2) || Input.GetKeyDown(KeyCode.Keypad2)) SetViewPreset(1);
            if (Input.GetKeyDown(KeyCode.Alpha3) || Input.GetKeyDown(KeyCode.Keypad3)) SetViewPreset(2);
            if (Input.GetKeyDown(KeyCode.Alpha4) || Input.GetKeyDown(KeyCode.Keypad4)) SetViewPreset(3);
            if (Input.GetKeyDown(KeyCode.V)) CycleView();
            if (Input.GetKeyDown(KeyCode.Home)) ResetView();

            if (!overUI)
            {
                // 右键拖动：绕目标旋转视角（左右改变朝向、上下改变俯仰）
                if (Input.GetMouseButton(1))
                {
                    yaw += Input.GetAxis("Mouse X") * 4.5f;
                    pitch -= Input.GetAxis("Mouse Y") * 3.5f;
                    pitch = Mathf.Clamp(pitch, 8f, 88f);
                }
                // 中键拖动：平移整个视角
                if (Input.GetMouseButton(2))
                {
                    float drag = distance * 0.05f;
                    target -= right * Input.GetAxis("Mouse X") * drag;
                    target -= forward * Input.GetAxis("Mouse Y") * drag;
                }
                // 滚轮：透视相机推进/拉远
                float wheel = Input.mouseScrollDelta.y;
                if (Mathf.Abs(wheel) > 0.01f)
                    distance = Mathf.Clamp(distance * (1f - wheel * 0.12f), 80f, 2800f);
            }
            target.x = Mathf.Clamp(target.x, -1500f, 1500f); target.z = Mathf.Clamp(target.z, -1500f, 1500f); // 覆盖 1024~2048 尺寸地图
            Apply();
        }

        public void Focus(Vector3 position) { target = position; distance = 180f; viewIndex = 1; Apply(); }

        // 按地图尺寸与地面高度构图（新随机地图开局 / 换图时调用）
        public void FrameMap(float mapSize, float groundY)
        {
            target = new Vector3(0f, groundY, 0f);
            distance = Mathf.Clamp(mapSize * 0.95f, 300f, 2400f);
            viewIndex = 1; yaw = 45f; pitch = 52f; Apply();
        }

        public void SetViewPreset(int index)
        {
            viewIndex = Mathf.Clamp(index, 0, ViewNames.Length - 1);
            switch (viewIndex)
            {
                case 0: pitch = 68f; yaw = 45f; distance = 2000f; break;  // 俯视全城
                case 1: pitch = 36f; yaw = 45f; distance = 620f; break;   // 城市远景（默认构图）
                case 2: pitch = 24f; yaw = 35f; distance = 380f; break;   // 低角观察
                case 3: pitch = 12f; yaw = 20f; distance = 140f; break;   // 街景
            }
            Apply();
        }

        public void CycleView() { SetViewPreset((viewIndex + 1) % ViewNames.Length); }
        public void ResetView() { target = Vector3.zero; SetViewPreset(1); }
        public void RotateBy(float dYaw, float dPitch) { yaw += dYaw; pitch = Mathf.Clamp(pitch + dPitch, 8f, 88f); Apply(); }
        public void ZoomBy(float delta) { distance = Mathf.Clamp(distance + delta, 14f, 300f); Apply(); }

        private void Apply()
        {
            var rotation = Quaternion.Euler(pitch, yaw, 0);
            transform.position = target + rotation * Vector3.back * distance;
            transform.rotation = rotation;
            QualitySettings.shadowDistance = Mathf.Clamp(distance * 0.55f, 220f, 900f);
        }
    }
}
