using System;
using System.Collections;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.Video;

// A lightweight first scene keeps rendering while Demo and its data files load.
public sealed class StartupLoadingVideo : MonoBehaviour
{
    public VideoClip clip;
    public string gameScene = "Assets/Scenes/Demo.unity";
    static StartupLoadingVideo instance;
    static string preparedDocumentsPath;
    VideoPlayer player;
    RenderTexture videoTexture;
    bool videoFailed;
    bool videoStarted;
    ThreadPriority previousLoadingPriority;

    public static bool DocumentsPrepared(string path) =>
        !string.IsNullOrEmpty(preparedDocumentsPath) &&
        string.Equals(preparedDocumentsPath, path, StringComparison.Ordinal);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetState()
    {
        instance = null;
        preparedDocumentsPath = null;
    }

    void Awake()
    {
        if (instance) { Destroy(gameObject); return; }
        instance = this;
        DontDestroyOnLoad(gameObject);
        previousLoadingPriority = Application.backgroundLoadingPriority;
        Application.backgroundLoadingPriority = ThreadPriority.Low;
        var cameraObject = new GameObject("Loading background", typeof(Camera));
        cameraObject.transform.SetParent(transform, false);
        var camera = cameraObject.GetComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.black;
        camera.cullingMask = 0;
        camera.depth = -100;
        var canvasObject = new GameObject("Loading video", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
        canvasObject.transform.SetParent(transform, false);
        var canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = short.MaxValue;
        var background = new GameObject("Black background", typeof(RectTransform), typeof(Image));
        background.transform.SetParent(canvas.transform, false);
        Stretch((RectTransform)background.transform);
        background.GetComponent<Image>().color = Color.black;
        if (!clip) { Debug.LogWarning("Startup loading video is missing.", this); return; }
        var picture = new GameObject("Picture", typeof(RectTransform), typeof(RawImage), typeof(AspectRatioFitter));
        picture.transform.SetParent(background.transform, false);
        Stretch((RectTransform)picture.transform);
        var fitter = picture.GetComponent<AspectRatioFitter>();
        fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
        fitter.aspectRatio = (float)clip.width / Mathf.Max(1, (int)clip.height);
        int width = Mathf.Clamp((int)clip.width, 1, 1920);
        int height = Mathf.Max(1, Mathf.RoundToInt(width / fitter.aspectRatio));
        videoTexture = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32);
        videoTexture.Create();
        Graphics.Blit(Texture2D.blackTexture, videoTexture);
        picture.GetComponent<RawImage>().texture = videoTexture;
        player = gameObject.AddComponent<VideoPlayer>();
        player.playOnAwake = false;
        player.clip = clip;
        player.renderMode = VideoRenderMode.RenderTexture;
        player.targetTexture = videoTexture;
        player.audioOutputMode = VideoAudioOutputMode.None;
        player.isLooping = false;
        player.waitForFirstFrame = true;
        player.timeUpdateMode = VideoTimeUpdateMode.UnscaledGameTime;
        // Pause retains the last decoded frame in the render texture; Stop clears it.
        player.loopPointReached += HoldLastFrame;
        player.errorReceived += VideoError;
        player.Prepare();
    }

    IEnumerator Start()
    {
        if (instance != this) yield break;
        string documentsPath = Info.ResolveDocumentsPath();
        Task install;
#if UNITY_ANDROID && !UNITY_EDITOR
        install = AndroidDataFiles.InstallAsync(documentsPath);
#else
        string source = Application.streamingAssetsPath;
        // F's static fields create Unity AnimationCurves; initialize them here,
        // before its filesystem-only copy method is called from a worker.
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(F).TypeHandle);
        install = Task.Run(() =>
        {
            Directory.CreateDirectory(documentsPath);
            F.CopyDocumentsData(source, documentsPath);
        });
#endif
        var loading = SceneManager.LoadSceneAsync(gameScene, LoadSceneMode.Single);
        loading.allowSceneActivation = false;
        // Decoder preparation, file installation and asynchronous scene loading run
        // together. The game never waits for the video to finish.
        while (!loading.isDone)
        {
            if (player && !videoFailed && !videoStarted && player.isPrepared)
            {
                videoStarted = true;
                player.Play();
            }
            if (install.IsCompleted && !loading.allowSceneActivation)
            {
                if (install.IsFaulted) Debug.LogException(install.Exception, this);
                else if (!install.IsCanceled) preparedDocumentsPath = documentsPath;
                loading.allowSceneActivation = true;
            }
            yield return null;
        }
        // Scene loading completes before some Start coroutines (localization).
        while (!F.I || !F.I.StartupReady) yield return null;
        gameObject.SetActive(false);
        Destroy(gameObject);
    }

    static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }
    void HoldLastFrame(VideoPlayer source) => source.Pause();
    void VideoError(VideoPlayer source, string message)
    {
        videoFailed = true;
        Debug.LogWarning("Loading video: " + message, this);
    }
    void OnDestroy()
    {
        if (instance != this) return;
        instance = null;
        Application.backgroundLoadingPriority = previousLoadingPriority;
        if (player)
        {
            player.loopPointReached -= HoldLastFrame;
            player.errorReceived -= VideoError;
            player.Stop();
            player.targetTexture = null;
        }
        if (videoTexture) { videoTexture.Release(); Destroy(videoTexture); }
    }
}
