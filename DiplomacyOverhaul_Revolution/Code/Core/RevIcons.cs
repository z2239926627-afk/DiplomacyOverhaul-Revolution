using System.IO;
using NeoModLoader.utils;
using UnityEngine;

namespace DiplomacyOverhaul.Revolution
{
    /// <summary>
    /// 与《外交大修》一致的资源挂载器：将 GameResources/ui/Icons/*.png 注册至 SpriteTextureLoader。
    /// 对大地图世界空间渲染的密谋图标（rev_plot_*），按原版 plot_alliance_create 的世界尺寸与锚点对齐 pixelsPerUnit，
    /// 解决密谋动画在大地图中显示过大的问题，同时保持 UI 像素清晰度不变。
    /// </summary>
    public static class RevIcons
    {
        public static void Load(string pModFolder)
        {
            string root = Path.Combine(pModFolder, "GameResources");
            if (!Directory.Exists(root)) return;

            Sprite refPlot = SpriteTextureLoader.getSprite("plots/icons/plot_alliance_create");

            foreach (string file in Directory.GetFiles(root, "*.png", SearchOption.AllDirectories))
            {
                Sprite[] sprites = SpriteLoadUtils.LoadSprites(file);
                if (sprites == null || sprites.Length == 0) continue;
                string rel = file.Substring(root.Length + 1).Replace('\\', '/');
                rel = rel.Substring(0, rel.Length - ".png".Length);

                Sprite sp = sprites[0];
                if (rel.Contains("rev_plot_") && sp != null && sp.texture != null)
                {
                    float ppu = (refPlot != null && refPlot.rect.width > 0f)
                        ? refPlot.pixelsPerUnit * (sp.rect.width / refPlot.rect.width)
                        : 100f;
                    Vector2 pivot = (refPlot != null && refPlot.rect.width > 0f && refPlot.rect.height > 0f)
                        ? new Vector2(refPlot.pivot.x / refPlot.rect.width, refPlot.pivot.y / refPlot.rect.height)
                        : new Vector2(0.5f, 0.5f);
                    sp = Sprite.Create(sp.texture, sp.rect, pivot, ppu, 0, SpriteMeshType.FullRect);
                }

                ResourcesPatch.PatchResource(rel, sp);
                SpriteTextureLoader._cached_sprites.Remove(rel);
            }
        }
    }
}
