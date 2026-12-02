using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Replays the local-space aircraft draw buffers at URP's opaque and transparent stages.
/// </summary>
public sealed class CharacterLocalModelViewRendererFeature : ScriptableRendererFeature
{
    sealed class LocalModelViewPass : ScriptableRenderPass
    {
        readonly bool transparent;

        public LocalModelViewPass(bool transparent, RenderPassEvent passEvent)
        {
            this.transparent = transparent;
            renderPassEvent = passEvent;
        }

        public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
        {
            Camera camera = renderingData.cameraData.camera;
            var instances = CharacterLocalModelView.Instances;
            for (int i = 0; i < instances.Count; i++)
            {
                CharacterLocalModelView instance = instances[i];
                if (instance == null || !instance.isActiveAndEnabled)
                {
                    continue;
                }

                instance.PrepareCameraForRender(camera, ref renderingData);
                if (!transparent)
                {
                    CommandBuffer shadow = instance.GetSelfShadowBuffer(camera);
                    if (shadow != null && shadow.sizeInBytes > 0)
                    {
                        context.ExecuteCommandBuffer(shadow);
                    }
                }

                CommandBuffer commands = instance.GetCameraBuffer(camera, transparent);
                if (commands == null || commands.sizeInBytes == 0)
                {
                    continue;
                }

                context.ExecuteCommandBuffer(commands);
            }
        }
    }

    LocalModelViewPass opaquePass;
    LocalModelViewPass transparentPass;
    static int activeCount;
    internal static bool IsAvailable { get { return activeCount > 0; } }

    public override void Create()
    {
        opaquePass = new LocalModelViewPass(false, RenderPassEvent.BeforeRenderingOpaques);
        transparentPass = new LocalModelViewPass(true, RenderPassEvent.AfterRenderingTransparents);
        activeCount++;
    }

    protected override void Dispose(bool disposing)
    {
        activeCount = Mathf.Max(0, activeCount - 1);
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        var instances = CharacterLocalModelView.Instances;
        for (int i = 0; i < instances.Count; i++)
        {
            if (instances[i] != null && instances[i].RendersCamera(renderingData.cameraData.camera))
            {
                renderer.EnqueuePass(opaquePass);
                renderer.EnqueuePass(transparentPass);
                return;
            }
        }
    }
}
