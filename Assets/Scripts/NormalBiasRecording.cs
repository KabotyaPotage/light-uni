using UnityEngine;
#if UNITY_EDITOR
using System.IO;
using UnityEditor.Recorder;
using UnityEditor.Recorder.Input;
#endif

public class NormalBiasRecording : MonoBehaviour
{
#if UNITY_EDITOR
    [SerializeField] private MeshRenderer[] targetRenderers;
    [SerializeField] private float minimumNormalBias;
    [SerializeField] private float maximumNormalBias = 0.1f;
    [SerializeField] private float depthBias = 0.001f;
    [SerializeField, Min(0.01f)] private float duration = 5.0f;

    private static readonly int NormalBiasId = Shader.PropertyToID("_NormalBias");
    private static readonly int DepthBiasId = Shader.PropertyToID("_DepthBias");

    private MaterialPropertyBlock _properties;
    private RecorderController _recorder;
    private float _elapsedTime;

    private void Start()
    {
        if (targetRenderers == null || targetRenderers.Length == 0)
        {
            Debug.LogError("NormalBiasRecording requires at least one Target Renderer.", this);
            enabled = false;
            return;
        }

        foreach (MeshRenderer targetRenderer in targetRenderers)
        {
            if (targetRenderer != null)
                continue;

            Debug.LogError("NormalBiasRecording contains an empty Target Renderer entry.", this);
            enabled = false;
            return;
        }

        _properties = new MaterialPropertyBlock();

        if (!TryGetAvailableOutputPath(out string outputPath))
        {
            Debug.LogError("All recording names from NormalBias0001.mp4 to NormalBias9999.mp4 are already in use.", this);
            enabled = false;
            return;
        }

        // Configure a Game View movie recording controlled by this component.
        RecorderControllerSettings controllerSettings =
            ScriptableObject.CreateInstance<RecorderControllerSettings>();
        MovieRecorderSettings movieSettings =
            ScriptableObject.CreateInstance<MovieRecorderSettings>();

        movieSettings.Enabled = true;
        movieSettings.OutputFormat = MovieRecorderSettings.VideoRecorderOutputFormat.MP4;
        movieSettings.OutputFile = outputPath;
        movieSettings.ImageInputSettings = new GameViewInputSettings();
        controllerSettings.AddRecorderSettings(movieSettings);
        controllerSettings.SetRecordModeToManual();

        SetBiases(minimumNormalBias);

        _recorder = new RecorderController(controllerSettings);
        _recorder.PrepareRecording();
        _recorder.StartRecording();
    }

    private void Update()
    {
        // Animate only the normal bias over the requested recording duration.
        _elapsedTime += Time.deltaTime;
        float progress = Mathf.Clamp01(_elapsedTime / duration);
        SetBiases(Mathf.Lerp(minimumNormalBias, maximumNormalBias, progress));

        if (progress < 1.0f)
            return;

        _recorder.StopRecording();
        UnityEditor.EditorApplication.isPlaying = false;
    }

    private void SetBiases(float normalBias)
    {
        // Preserve existing overrides while applying variable normal and fixed depth biases.
        foreach (MeshRenderer targetRenderer in targetRenderers)
        {
            targetRenderer.GetPropertyBlock(_properties);
            _properties.SetFloat(NormalBiasId, normalBias);
            _properties.SetFloat(DepthBiasId, depthBias);
            targetRenderer.SetPropertyBlock(_properties);
        }
    }

    private static bool TryGetAvailableOutputPath(out string outputPath)
    {
        // Select the first unused four-digit suffix without overwriting an existing movie.
        string recordingDirectory = Path.GetFullPath(
            Path.Combine(Application.dataPath, "..", "Recordings"));

        for (int number = 1; number <= 9999; number++)
        {
            string candidate = Path.Combine(recordingDirectory, $"NormalBias{number:D4}");
            if (!File.Exists(candidate + ".mp4"))
            {
                outputPath = candidate;
                return true;
            }
        }

        outputPath = null;
        return false;
    }
#endif
}
