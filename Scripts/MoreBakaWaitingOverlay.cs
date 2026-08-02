using System;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Runs;

namespace MoreBakaOptions.Scripts;

internal sealed class MoreBakaWaitingOverlay : IDisposable
{
    private const string LoadingOverlayScenePath = "res://scenes/screens/main_menu/loading_overlay.tscn";
    private readonly Control? _root;

    private MoreBakaWaitingOverlay(Control? root)
    {
        _root = root;
    }

    public static IDisposable ShowIfLocal(Player player)
    {
        if (!IsLocalPlayer(player))
        {
            return NullDisposable.Instance;
        }

        return new MoreBakaWaitingOverlay(CreateRoot());
    }

    public void Dispose()
    {
        _root?.QueueFree();
    }

    private static bool IsLocalPlayer(Player player)
    {
        return RunManager.Instance.NetService.NetId == player.NetId;
    }

    private static Control? CreateRoot()
    {
        if (Engine.GetMainLoop() is not SceneTree sceneTree)
        {
            return null;
        }

        var root = CreateGameLoadingOverlay() ?? CreateFallbackRoot();
        root.Name = "MoreBakaOptionsWaitingOverlay";
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);

        sceneTree.Root.AddChild(root);
        return root;
    }

    private static Control? CreateGameLoadingOverlay()
    {
        try
        {
            var scene = ResourceLoader.Load<PackedScene>(LoadingOverlayScenePath);
            if (scene is null)
            {
                return null;
            }

            var node = scene.Instantiate();
            if (node is Control control)
            {
                return control;
            }

            node.QueueFree();
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to instantiate STS2 loading overlay for MoreBaka waiting state: {ex}");
        }

        return null;
    }

    private static Control CreateFallbackRoot()
    {
        var root = new Control
        {
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);

        var dim = new ColorRect
        {
            Color = new Color(0f, 0f, 0f, 0.35f),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        dim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        root.AddChild(dim);

        var label = new Label
        {
            Text = "\u7B49\u5F85...",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            LabelSettings = new LabelSettings
            {
                FontSize = 32,
                FontColor = Colors.White,
                OutlineColor = Colors.Black,
                OutlineSize = 4
            }
        };
        label.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        root.AddChild(label);

        return root;
    }

    private sealed class NullDisposable : IDisposable
    {
        public static readonly NullDisposable Instance = new();

        public void Dispose()
        {
        }
    }
}
