#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class SceneViewCapture
{
    private const string MenuPath = "Tools/Scene View Capture/Capture Screenshot...";

    [MenuItem(MenuPath)]
    private static void CaptureScreenshot()
    {
        SceneView sceneView = SceneView.lastActiveSceneView;
        Camera sceneCamera = sceneView != null ? sceneView.camera : null;

        if (sceneCamera == null)
        {
            EditorUtility.DisplayDialog(
                "Scene View Capture",
                "No active Scene view camera was found.",
                "OK");
            return;
        }

        int width = sceneCamera.pixelWidth;
        int height = sceneCamera.pixelHeight;

        if (width <= 0 || height <= 0)
        {
            EditorUtility.DisplayDialog(
                "Scene View Capture",
                "The active Scene view has no drawable area.",
                "OK");
            return;
        }

        string fileName = $"SceneView_{DateTime.Now:yyyyMMdd_HHmmss}.png";
        string savePath = EditorUtility.SaveFilePanel(
            "Save Scene View Screenshot",
            Application.dataPath,
            fileName,
            "png");

        if (string.IsNullOrEmpty(savePath))
        {
            return;
        }

        CaptureAndSave(sceneCamera, width, height, savePath);
    }

    [MenuItem(MenuPath, true)]
    private static bool ValidateCaptureScreenshot()
    {
        return SceneView.lastActiveSceneView != null;
    }

    private static void CaptureAndSave(Camera sourceCamera, int width, int height, string savePath)
    {
        GameObject captureCameraObject = null;
        Camera captureCamera = null;
        RenderTexture renderTexture = null;
        Texture2D screenshot = null;
        RenderTexture previousActiveTexture = RenderTexture.active;

        try
        {
            // Render through a temporary camera so the Scene view camera remains untouched.
            captureCameraObject = new GameObject("Scene View Capture Camera")
            {
                hideFlags = HideFlags.HideAndDontSave
            };

            captureCamera = captureCameraObject.AddComponent<Camera>();
            captureCamera.CopyFrom(sourceCamera);
            captureCamera.transform.SetPositionAndRotation(
                sourceCamera.transform.position,
                sourceCamera.transform.rotation);
            captureCamera.enabled = false;

            // Match the current Scene view's drawable pixel size.
            renderTexture = RenderTexture.GetTemporary(
                width,
                height,
                24,
                RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.sRGB);
            captureCamera.targetTexture = renderTexture;
            captureCamera.Render();

            // Read the rendered pixels into a CPU texture and encode them as PNG.
            RenderTexture.active = renderTexture;
            screenshot = new Texture2D(width, height, TextureFormat.RGBA32, false);
            screenshot.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
            screenshot.Apply(false, false);

            byte[] pngData = ImageConversion.EncodeToPNG(screenshot);
            File.WriteAllBytes(savePath, pngData);

            // Import immediately when the selected destination is inside this project.
            string projectRelativePath = FileUtil.GetProjectRelativePath(savePath);
            if (!string.IsNullOrEmpty(projectRelativePath))
            {
                AssetDatabase.ImportAsset(projectRelativePath);
            }

            Debug.Log($"Scene view screenshot saved: {savePath}");
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            EditorUtility.DisplayDialog(
                "Scene View Capture",
                $"Failed to save the screenshot.\n\n{exception.Message}",
                "OK");
        }
        finally
        {
            RenderTexture.active = previousActiveTexture;

            if (captureCamera != null)
            {
                captureCamera.targetTexture = null;
            }

            if (renderTexture != null)
            {
                RenderTexture.ReleaseTemporary(renderTexture);
            }

            if (screenshot != null)
            {
                UnityEngine.Object.DestroyImmediate(screenshot);
            }

            if (captureCameraObject != null)
            {
                UnityEngine.Object.DestroyImmediate(captureCameraObject);
            }
        }
    }
}
#endif
