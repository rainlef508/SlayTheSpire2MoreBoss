using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;

namespace MoreBakaOptions.Scripts;

internal static class ModConfigBridge
{
    internal const string SealedDraftPackSizeKey = "sealedDraftPackSize";
    internal const string SealedDraftCardsToDraftKey = "sealedDraftCardsToDraft";
    internal const string SealedDraftInitialUpgradesKey = "sealedDraftInitialUpgrades";

    private static bool _available;
    private static bool _registered;
    private static Type? _apiType;
    private static Type? _entryType;
    private static Type? _configTypeEnum;

    internal static void DeferredRegister()
    {
        if (Engine.GetMainLoop() is not SceneTree tree)
        {
            Detect();
            if (_available)
            {
                Register();
            }

            return;
        }

        tree.ProcessFrame += OnNextFrame;
    }

    internal static T GetValue<T>(string key, T fallback)
    {
        if (!_available)
        {
            Detect();
        }

        if (!_available)
        {
            return fallback;
        }

        try
        {
            var result = _apiType!.GetMethod("GetValue", BindingFlags.Public | BindingFlags.Static)
                ?.MakeGenericMethod(typeof(T))
                ?.Invoke(null, [MoreBakaOptions.Scripts.Entry.ModId, key]);
            return result is not null ? (T)result : fallback;
        }
        catch
        {
            return fallback;
        }
    }

    private static void OnNextFrame()
    {
        if (Engine.GetMainLoop() is SceneTree tree)
        {
            tree.ProcessFrame -= OnNextFrame;
        }

        Detect();
        if (_available)
        {
            Register();
        }
    }

    private static void Detect()
    {
        try
        {
            var allTypes = AppDomain.CurrentDomain.GetAssemblies()
                .SelectMany(assembly =>
                {
                    try
                    {
                        return assembly.GetTypes();
                    }
                    catch
                    {
                        return Type.EmptyTypes;
                    }
                })
                .ToArray();

            _apiType = allTypes.FirstOrDefault(type => type.FullName == "ModConfig.ModConfigApi");
            _entryType = allTypes.FirstOrDefault(type => type.FullName == "ModConfig.ConfigEntry");
            _configTypeEnum = allTypes.FirstOrDefault(type => type.FullName == "ModConfig.ConfigType");
            _available = _apiType is not null && _entryType is not null && _configTypeEnum is not null;
        }
        catch
        {
            _available = false;
        }
    }

    private static void Register()
    {
        if (_registered)
        {
            return;
        }

        _registered = true;

        try
        {
            var entries = BuildEntries();
            var displayNames = new Dictionary<string, string>
            {
                ["en"] = "More Baka Options",
                ["zhs"] = "更多笨蛋选项"
            };

            var registerMethod = _apiType!.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(method => method.Name == "Register")
                .OrderByDescending(method => method.GetParameters().Length)
                .First();

            if (registerMethod.GetParameters().Length == 4)
            {
                registerMethod.Invoke(null, [MoreBakaOptions.Scripts.Entry.ModId, displayNames["en"], displayNames, entries]);
            }
            else
            {
                registerMethod.Invoke(null, [MoreBakaOptions.Scripts.Entry.ModId, displayNames["en"], entries]);
            }
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[{MoreBakaOptions.Scripts.Entry.ModId}] ModConfig registration failed: {ex}");
        }
    }

    private static Array BuildEntries()
    {
        var list = new List<object>
        {
            ConfigEntry(cfg =>
            {
                Set(cfg, "Label", "Sealed Draft");
                Set(cfg, "Labels", L("Sealed Draft", "现开套牌：轮抓"));
                Set(cfg, "Type", EnumVal("Header"));
            }),
            ConfigEntry(cfg =>
            {
                Set(cfg, "Key", SealedDraftPackSizeKey);
                Set(cfg, "Label", "Pack Size");
                Set(cfg, "Labels", L("Pack Size", "每包牌数"));
                Set(cfg, "Type", EnumVal("Slider"));
                Set(cfg, "DefaultValue", 30f);
                Set(cfg, "Min", 1f);
                Set(cfg, "Max", 100f);
                Set(cfg, "Step", 1f);
                Set(cfg, "Format", "F0");
                Set(cfg, "Description", "Cards generated in each starting draft pack. Host setting only.");
                Set(cfg, "Descriptions", L(
                    "Cards generated in each starting draft pack. Host setting only.",
                    "每个初始轮抓牌堆生成的牌数。只读取主机设置。"));
            }),
            ConfigEntry(cfg =>
            {
                Set(cfg, "Key", SealedDraftCardsToDraftKey);
                Set(cfg, "Label", "Cards to Draft");
                Set(cfg, "Labels", L("Cards to Draft", "选牌张数"));
                Set(cfg, "Type", EnumVal("Slider"));
                Set(cfg, "DefaultValue", 10f);
                Set(cfg, "Min", 1f);
                Set(cfg, "Max", 50f);
                Set(cfg, "Step", 1f);
                Set(cfg, "Format", "F0");
                Set(cfg, "Description", "Cards each player drafts into their starting deck. Host setting only.");
                Set(cfg, "Descriptions", L(
                    "Cards each player drafts into their starting deck. Host setting only.",
                    "每名玩家通过轮抓加入起始牌组的牌数。只读取主机设置。"));
            }),
            ConfigEntry(cfg =>
            {
                Set(cfg, "Key", SealedDraftInitialUpgradesKey);
                Set(cfg, "Label", "Upgraded Cards");
                Set(cfg, "Labels", L("Upgraded Cards", "初始升级牌数"));
                Set(cfg, "Type", EnumVal("Slider"));
                Set(cfg, "DefaultValue", 5f);
                Set(cfg, "Min", 0f);
                Set(cfg, "Max", 50f);
                Set(cfg, "Step", 1f);
                Set(cfg, "Format", "F0");
                Set(cfg, "Description", "Cards randomly upgraded in each starting draft pack. Host setting only.");
                Set(cfg, "Descriptions", L(
                    "Cards randomly upgraded in each starting draft pack. Host setting only.",
                    "每个初始轮抓牌堆中随机升级的牌数。只读取主机设置。"));
            })
        };

        var result = Array.CreateInstance(_entryType!, list.Count);
        for (var i = 0; i < list.Count; i++)
        {
            result.SetValue(list[i], i);
        }

        return result;
    }

    private static object ConfigEntry(Action<object> configure)
    {
        var inst = Activator.CreateInstance(_entryType!)!;
        configure(inst);
        return inst;
    }

    private static void Set(object obj, string name, object value)
    {
        obj.GetType().GetProperty(name)?.SetValue(obj, value);
    }

    private static Dictionary<string, string> L(string en, string zhs)
    {
        return new Dictionary<string, string>
        {
            ["en"] = en,
            ["zhs"] = zhs
        };
    }

    private static object EnumVal(string name)
    {
        return Enum.Parse(_configTypeEnum!, name);
    }
}
