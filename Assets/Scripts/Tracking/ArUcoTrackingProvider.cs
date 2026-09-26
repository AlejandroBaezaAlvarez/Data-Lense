using System;
using UnityEngine;
using UnityEngine.UI;

namespace DataLense.Tracking
{
    public class ArUcoTrackingProvider : MonoBehaviour, ITrackingTarget
    {
        [Header("Marker Configuration")]
        [SerializeField] private ArUcoDictionaryType dictionaryType = ArUcoDictionaryType.DICT_6X6_250;
        [SerializeField] private int markerId = 0;
        [Tooltip("Printed marker side size in meters (e.g. 0.15 for 15x15 cm)")]
        [SerializeField] private float markerSizeMeters = 0.15f;

        [Header("Camera Intrinsic Calibration")]
        [Tooltip("Derive fx/fy/cx/cy from the webcam's field of view below. Turn this " +
                 "off and fill fx/fy/cx/cy by hand if you have calibrated the camera " +
                 "properly (that is the only way to get accurate distances).")]
        [SerializeField] private bool autoCalculateIntrinsics = true;

        [Tooltip("VERTICAL field of view of the PHYSICAL webcam, in degrees. This is " +
                 "a property of the capture device, not of the Unity camera: the " +
                 "intrinsics used to be derived from targetCamera.fieldOfView (60 by " +
                 "default), which has nothing to do with the lens and produced a ~40% " +
                 "scale error against a typical webcam. Logitech C920: ~43.3 vertical " +
                 "at 16:9. Most laptop webcams sit between 40 and 50.")]
        [Range(20f, 120f)]
        [SerializeField] private float webcamVerticalFovDegrees = 43.3f;

        [SerializeField] private float fx = 800f;
        [SerializeField] private float fy = 800f;
        [SerializeField] private float cx = 640f;
        [SerializeField] private float cy = 360f;

        [Header("Camera and Capture")]
        [SerializeField] private Camera targetCamera;
        [SerializeField] private int requestedWidth = 640;
        [SerializeField] private int requestedHeight = 480;
        [SerializeField] private int requestedFPS = 30;
        [SerializeField] private bool renderVideoBackground = true;

        [Tooltip("Mirror the captured frame left-to-right. Needed for front-facing / " +
                 "selfie cameras, which hand Unity an already-mirrored image. This " +
                 "used to be applied unconditionally, hard-coded for one specific " +
                 "webcam, which mirrored the marker position on every other device.")]
        [SerializeField] private bool mirrorHorizontally = false;

        [Header("Suavizado y Filtrado")]
        [Range(0f, 1f)]
        [SerializeField] private float smoothing = 0.35f;
        [SerializeField] private int framesToLoseTracking = 5;

        private WebCamTexture webCamTexture;
        private Color32[] pixelBuffer;
        private ArUcoDetector detector;
        private bool isTracked = false;
        private int framesWithoutDetection = 0;
        private RawImage backgroundImage;
        private Canvas backgroundCanvas;

        private Vector3 smoothedPosition;
        private Quaternion smoothedRotation = Quaternion.identity;
        private Vector2[] lastDetectedCorners;

        public bool IsTracked => isTracked;
        public Vector3 Position => transform.position;
        public Quaternion Rotation => transform.rotation;
        public Pose Pose => new Pose(transform.position, transform.rotation);
        public Vector2[] LastDetectedCorners => lastDetectedCorners;
        public WebCamTexture ActiveWebcam => webCamTexture;

        public event Action<bool> OnTrackingChanged;

        private void Awake()
        {
            EnsureDetector();
            if (targetCamera == null)
            {
                targetCamera = Camera.main;
            }
            Debug.Log("[Tracking] ArUco Provider Initialized (Marker ID: " + markerId + ", Size: " + markerSizeMeters + "m)");
        }

        private void EnsureDetector()
        {
            if (detector == null)
            {
                detector = new ArUcoDetector();
            }
        }

        private void OnEnable()
        {
#if UNITY_STANDALONE && !UNITY_EDITOR
            StartWebcam();
#endif
        }

        private void OnDisable()
        {
            StopWebcam();
            if (isTracked)
            {
                isTracked = false;
                Debug.Log("[Tracking] ArUco Marker LOST (Disabled)");
                OnTrackingChanged?.Invoke(false);
            }
        }

        private void OnDestroy()
        {
            StopWebcam();
        }

        public void StartWebcam()
        {
            if (webCamTexture != null && webCamTexture.isPlaying) return;

#if UNITY_ANDROID && !UNITY_EDITOR
            if (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Camera))
            {
                UnityEngine.Android.Permission.RequestUserPermission(UnityEngine.Android.Permission.Camera);
                StartCoroutine(WaitForCameraPermission());
                return;
            }
#endif

            WebCamDevice[] devices = WebCamTexture.devices;
            if (devices.Length == 0)
            {
                Debug.LogWarning("[Tracking] ArUco Provider: No webcam devices found.");
                return;
            }

            webCamTexture = new WebCamTexture(devices[0].name, requestedWidth, requestedHeight, requestedFPS);
            webCamTexture.Play();
            Debug.Log("[Tracking] ArUco Provider: Webcam started (" + devices[0].name + ")");

            if (renderVideoBackground)
            {
                SetupBackgroundQuad();
            }
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        private System.Collections.IEnumerator WaitForCameraPermission()
        {
            float timeout = 10f;
            while (timeout > 0f && !UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Camera))
            {
                yield return new WaitForSeconds(0.5f);
                timeout -= 0.5f;
            }
            if (UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Camera))
            {
                StartWebcam();
            }
            else
            {
                Debug.LogWarning("[Tracking] Camera permission denied by user.");
            }
        }
#endif

        public void StopWebcam()
        {
            DestroyBackgroundQuad();
            if (webCamTexture != null)
            {
                if (webCamTexture.isPlaying) webCamTexture.Stop();
                Destroy(webCamTexture);
                webCamTexture = null;
            }
        }

        private void SetupBackgroundQuad()
        {
            if (!renderVideoBackground) return;
            if (backgroundCanvas != null) return;

            GameObject canvasGO = new GameObject("WebcamCanvas");
            backgroundCanvas = canvasGO.AddComponent<Canvas>();
            backgroundCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            backgroundCanvas.sortingOrder = -100;
            canvasGO.AddComponent<CanvasScaler>();
            canvasGO.AddComponent<GraphicRaycaster>();

            GameObject rawImageGO = new GameObject("WebcamImage");
            rawImageGO.transform.SetParent(canvasGO.transform, false);
            backgroundImage = rawImageGO.AddComponent<RawImage>();

            RectTransform rt = backgroundImage.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            backgroundImage.color = Color.white;
            if (webCamTexture != null)
            {
                backgroundImage.texture = webCamTexture;
            }
        }

        private void FitBackgroundQuad()
        {
            // El RawImage con anchors 0-1 ya cubre toda la pantalla, no hace falta nada
        }

        private void DestroyBackgroundQuad()
        {
            if (backgroundCanvas != null)
            {
                Destroy(backgroundCanvas.gameObject);
                backgroundCanvas = null;
                backgroundImage = null;
            }
        }

        private void Update()
        {
            if (backgroundImage != null && webCamTexture != null && backgroundImage.texture != webCamTexture)
            {
                backgroundImage.texture = webCamTexture;
            }

            if (webCamTexture == null || !webCamTexture.isPlaying || !webCamTexture.didUpdateThisFrame)
                return;

            int w = webCamTexture.width;
            int h = webCamTexture.height;
            if (w <= 0 || h <= 0) return;

            // Reuse one buffer. GetPixels32() with no argument allocates a fresh
            // Color32[] every frame -- about 1.2 MB at 640x480, i.e. tens of MB of
            // garbage per second -- while the overload that fills an existing array
            // allocates nothing. The field was already declared for this and unused.
            int needed = w * h;
            if (pixelBuffer == null || pixelBuffer.Length != needed)
                pixelBuffer = new Color32[needed];
            webCamTexture.GetPixels32(pixelBuffer);

            // GetPixels32 returns rows bottom-up (Unity's texture origin is
            // bottom-left) but the detector and the pose estimator both assume the
            // OpenCV convention, origin top-left with Y growing downwards. Without
            // this flip every detected corner was vertically mirrored, so the
            // recovered marker pose was mirrored too.
            FlipVertical(pixelBuffer, w, h);

            if (mirrorHorizontally) FlipHorizontal(pixelBuffer, w, h);

            ProcessFrame(pixelBuffer, w, h);
        }

        private static void FlipVertical(Color32[] buf, int w, int h)
        {
            for (int y = 0; y < h / 2; y++)
            {
                int top = y * w;
                int bot = (h - 1 - y) * w;
                for (int x = 0; x < w; x++)
                {
                    Color32 tmp = buf[top + x];
                    buf[top + x] = buf[bot + x];
                    buf[bot + x] = tmp;
                }
            }
        }

        private static void FlipHorizontal(Color32[] buf, int w, int h)
        {
            int half = w / 2;
            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                for (int x = 0; x < half; x++)
                {
                    Color32 tmp = buf[row + x];
                    buf[row + x] = buf[row + w - 1 - x];
                    buf[row + w - 1 - x] = tmp;
                }
            }
        }

        /// <summary>
        /// Procesa un fotograma de imagen para detectar el marcador ArUco y estimar su pose 3D.
        /// </summary>
        public bool ProcessFrame(Color32[] pixels, int imgWidth, int imgHeight)
        {
            if (pixels == null || pixels.Length == 0) return false;
            
            EnsureDetector();

            if (autoCalculateIntrinsics)
            {
                // Focal length from the WEBCAM's field of view, not the render
                // camera's. Still an approximation (it assumes square pixels and no
                // lens distortion), but at least it is derived from the device that
                // actually took the picture.
                float fovRad = Mathf.Clamp(webcamVerticalFovDegrees, 1f, 179f) * Mathf.Deg2Rad;
                fy = (imgHeight * 0.5f) / Mathf.Tan(fovRad * 0.5f);
                fx = fy;
                cx = imgWidth * 0.5f;
                cy = imgHeight * 0.5f;
            }

            bool detected = detector.DetectMarker(pixels, imgWidth, imgHeight, dictionaryType, markerId, out Vector2[] corners);

            if (detected)
            {
                lastDetectedCorners = corners;
                framesWithoutDetection = 0;

                Transform camTransform = targetCamera != null ? targetCamera.transform : null;
                if (ArUcoPoseEstimator.EstimatePose(corners, markerSizeMeters, fx, fy, cx, cy, camTransform, out Vector3 rawPos, out Quaternion rawRot))
                {
                    if (!isTracked)
                    {
                        smoothedPosition = rawPos;
                        smoothedRotation = rawRot;
                        isTracked = true;
                        Debug.Log("[Tracking] ArUco Marker DETECTED (ID: " + markerId + ")");
                        Debug.Log("[Tracking] ArUco Position: " + rawPos);
                        Debug.Log("[Tracking] ArUco Rotation: " + rawRot.eulerAngles);
                        OnTrackingChanged?.Invoke(true);
                    }
                    else
                    {
                        smoothedPosition = Vector3.Lerp(smoothedPosition, rawPos, 1f - smoothing);
                        smoothedRotation = Quaternion.Slerp(smoothedRotation, rawRot, 1f - smoothing);
                    }

                    transform.position = smoothedPosition;
                    transform.rotation = smoothedRotation;
                }
            }
            else
            {
                if (isTracked)
                {
                    framesWithoutDetection++;
                    if (framesWithoutDetection >= framesToLoseTracking)
                    {
                        isTracked = false;
                        lastDetectedCorners = null;
                        Debug.Log("[Tracking] ArUco Marker LOST (ID: " + markerId + ")");
                        OnTrackingChanged?.Invoke(false);
                    }
                }
            }

            return isTracked;
        }
    }
}

