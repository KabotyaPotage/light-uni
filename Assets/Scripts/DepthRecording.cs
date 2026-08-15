using UnityEngine;
#if UNITY_EDITOR
using System.IO;
using UnityEditor.Recorder;
using UnityEditor.Recorder.Input;
#endif

public class DepthRecording : MonoBehaviour
{
#if UNITY_EDITOR
    [SerializeField] private Renderer[] targetRenderers;
    [SerializeField] private float minimumBias;
    [SerializeField] private float maximumBias = 0.01f;
    [SerializeField, Min(0.01f)] private float duration = 5.0f;

    private static readonly int DepthBiasId = Shader.PropertyToID("_DepthBias");

    private MaterialPropertyBlock _properties;
    private RecorderController _recorder;
    private float _elapsedTime;

    private void Start()
    {
        if (targetRenderers == null || targetRenderers.Length == 0)
        {
            Debug.LogError("DepthRecording requires at least one Target Renderer.", this);
            enabled = false;
            return;
        }

        foreach (Renderer targetRenderer in targetRenderers)
        {
            if (targetRenderer != null)
                continue;

            Debug.LogError("DepthRecording contains an empty Target Renderer entry.", this);
            enabled = false;
            return;
        }

        _properties = new MaterialPropertyBlock();

        if (!TryGetAvailableOutputPath(out string outputPath))
        {
            Debug.LogError("All recording names from DepthBias0001.mp4 to DepthBias9999.mp4 are already in use.", this);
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

        _recorder = new RecorderController(controllerSettings);
        _recorder.PrepareRecording();
        _recorder.StartRecording();

        SetDepthBias(minimumBias);
    }

    private void Update()
    {
        // Animate the bias over exactly the requested recording duration.
        _elapsedTime += Time.deltaTime;
        float progress = Mathf.Clamp01(_elapsedTime / duration);
        SetDepthBias(Mathf.Lerp(minimumBias, maximumBias, progress));

        if (progress < 1.0f)
            return;

        _recorder.StopRecording();
        UnityEditor.EditorApplication.isPlaying = false;
    }

    private void SetDepthBias(float value)
    {
        // Apply the same bias while preserving each renderer's existing overrides.
        foreach (Renderer targetRenderer in targetRenderers)
        {
            targetRenderer.GetPropertyBlock(_properties);
            _properties.SetFloat(DepthBiasId, value);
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
            string candidate = Path.Combine(recordingDirectory, $"DepthBias{number:D4}");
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
