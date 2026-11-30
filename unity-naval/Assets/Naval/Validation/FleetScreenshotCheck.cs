using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace Galleon
{
    public sealed partial class FleetCheck
    {
        void PhotographFleetMenuCamera(string label) => PhotographFleetMenuCamera(game, output, label, Require);

        internal static void PhotographFleetMenuCamera(NavalGame game, string output, string label,
            System.Action<bool, string> require) =>
            PhotographOverlay(game.MainCamera, game.Menu.GetComponent<Canvas>(), output, label, require, checkSelectionRail: true);

        static void PhotographOverlay(Camera sceneCamera, Canvas canvas, string output, string label,
            System.Action<bool, string> require, bool checkSelectionRail = false)
        {
            var sceneViewport = sceneCamera.rect;
            var sceneAspect = sceneCamera.aspect;
            var sceneTarget = sceneCamera.targetTexture;
            var renderTarget = RenderTexture.active;
            var canvasMode = canvas.renderMode;
            var canvasCamera = canvas.worldCamera;
            float canvasDistance = canvas.planeDistance;
            int width = Screen.width, height = Screen.height;
            int previewWidth = Mathf.Max(1, Mathf.RoundToInt(width * sceneViewport.width));
            int previewHeight = Mathf.Max(1, Mathf.RoundToInt(height * sceneViewport.height));
            var preview = new RenderTexture(previewWidth, previewHeight, 24, RenderTextureFormat.ARGB32);
            var composite = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            GameObject cameraObject = null, backdrop = null;
            Texture2D previewImage = null, overlayImage = null;
            try
            {
                require(preview.Create() && composite.Create(), "created the separate scene and full-frame overlay capture targets");
                sceneCamera.targetTexture = preview;
                sceneCamera.rect = new Rect(0f, 0f, 1f, 1f);
                sceneCamera.aspect = sceneAspect;
                previewImage = RenderScreenshot(sceneCamera, preview);
                int previewColors = ScreenshotColors(previewImage);
                require(previewColors > 30, $"rendered the original scene camera viewport with {previewColors} sampled colors");

                // A second camera renders the real canvas over a texture of its original 3D viewport.
                cameraObject = new GameObject("Validation overlay camera", typeof(Camera));
                cameraObject.transform.position = new Vector3(0f, 0f, -10000f);
                var uiCamera = cameraObject.GetComponent<Camera>();
                uiCamera.enabled = false;
                uiCamera.allowHDR = false;
                uiCamera.clearFlags = CameraClearFlags.SolidColor;
                uiCamera.backgroundColor = Color.black;
                uiCamera.farClipPlane = 5f;
                uiCamera.targetTexture = composite;

                backdrop = new GameObject("Validation preview backdrop", typeof(RectTransform), typeof(UnityEngine.UI.RawImage));
                var rect = backdrop.GetComponent<RectTransform>();
                rect.SetParent(canvas.transform, false);
                rect.SetAsFirstSibling();
                rect.anchorMin = sceneViewport.min;
                rect.anchorMax = sceneViewport.max;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
                var raw = backdrop.GetComponent<UnityEngine.UI.RawImage>();
                raw.texture = previewImage;
                raw.raycastTarget = false;

                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = uiCamera;
                canvas.planeDistance = 1f;
                Canvas.ForceUpdateCanvases();
                overlayImage = RenderScreenshot(uiCamera, composite);
                File.WriteAllBytes(Path.Combine(output, label + ".png"), overlayImage.EncodeToPNG());
                require(ScreenshotColors(overlayImage) > 30,
                    $"rendered {label} offscreen at {width}x{height} with the overlay above the original camera viewport");
                if (checkSelectionRail)
                {
                    Color32 side = overlayImage.GetPixel((int)(width * sceneViewport.xMin * .25f), height * 3 / 4);
                    require(side.g > 16, $"the fleet selection rail is visible in {label}");
                }
            }
            finally
            {
                if (backdrop)
                {
                    backdrop.SetActive(false);
                    Destroy(backdrop);
                }
                canvas.renderMode = canvasMode;
                canvas.worldCamera = canvasCamera;
                canvas.planeDistance = canvasDistance;
                Canvas.ForceUpdateCanvases();
                sceneCamera.targetTexture = sceneTarget;
                sceneCamera.rect = sceneViewport;
                sceneCamera.aspect = sceneAspect;
                RenderTexture.active = renderTarget;
                if (cameraObject) Destroy(cameraObject);
                if (previewImage) Destroy(previewImage);
                if (overlayImage) Destroy(overlayImage);
                preview.Release();
                composite.Release();
                Destroy(preview);
                Destroy(composite);
            }
        }

        static Texture2D RenderScreenshot(Camera camera, RenderTexture target)
        {
            RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = target });
            RenderTexture.active = target;
            var image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false);
            image.Apply(false);
            return image;
        }

        static int ScreenshotColors(Texture2D image)
        {
            var colors = new HashSet<Color32>();
            var pixels = image.GetPixels32();
            for (int i = 0; i < pixels.Length; i += 283) colors.Add(pixels[i]);
            return colors.Count;
        }
    }
}
