using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace TerraDrive.Editor
{
    public static class MenuVisualCapture
    {
        // Editor evidence only: render the actual scene and world UI from the active view.
        public static string Save(string name)
        {
            if (!Regex.IsMatch(name, "^[A-Za-z0-9_-]+$")) throw new System.ArgumentException("Use a plain screenshot name.");
            var source = Camera.main;
            if (source == null) throw new System.InvalidOperationException("No active menu view.");
            var go = new GameObject("Temporary UI review camera");
            var camera = go.AddComponent<Camera>();
            camera.CopyFrom(source); camera.enabled = false;
            camera.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
            go.AddComponent<UniversalAdditionalCameraData>();
            var target = RenderTexture.GetTemporary(1600, 900, 24);
            var previous = RenderTexture.active;
            Texture2D texture = null;
            try
            {
                camera.targetTexture = target; camera.aspect = 16f / 9f; camera.ResetProjectionMatrix();
                Canvas.ForceUpdateCanvases(); camera.Render();
                RenderTexture.active = target;
                texture = new Texture2D(1600, 900, TextureFormat.RGB24, false);
                texture.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0); texture.Apply();
                const string directory = "Library/TerraDrive/UIReview";
                Directory.CreateDirectory(directory);
                string path = directory + "/" + name + ".png";
                File.WriteAllBytes(path, texture.EncodeToPNG());
                return Path.GetFullPath(path);
            }
            finally
            {
                camera.targetTexture = null; RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                if (texture != null) Object.DestroyImmediate(texture);
                Object.DestroyImmediate(go);
            }
        }
    }
}
