using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Runs;
using MoreBakaOptions.Scripts.Modifiers;

namespace MoreBakaOptions.Scripts.Patches;

[HarmonyPatch]
public static class NeowModifierPatches
{
    private static readonly MethodInfo GenerateInitialOptionsMethod =
        AccessTools.Method(typeof(Neow), "GenerateInitialOptions");
    private static readonly MethodInfo SetEventStateMethod =
        AccessTools.Method(typeof(EventModel), "SetEventState");
    private static readonly AccessTools.FieldRef<Neow, List<EventOption>> ModifierOptionsRef =
        AccessTools.FieldRefAccess<Neow, List<EventOption>>("_modifierOptions");
    private static readonly AccessTools.FieldRef<EventModel, bool> IsFinishedRef =
        AccessTools.FieldRefAccess<EventModel, bool>("_isFinished");
    private static readonly ConditionalWeakTable<Neow, NormalNeowPhase> NormalPhaseByEvent = new();
    [ThreadStatic]
    private static bool _generatingNormalOptions;

    [HarmonyPatch(typeof(Neow), "GenerateInitialOptions")]
    [HarmonyPostfix]
    public static void UseNormalOptionsWhenNoModifierOptions(
        Neow __instance,
        ref IReadOnlyList<EventOption> __result)
    {
        if (_generatingNormalOptions ||
            NormalPhaseByEvent.TryGetValue(__instance, out _) ||
            !TryGetActiveRunState(out var runState))
        {
            return;
        }

        try
        {
            if (ModifierOptionsRef(__instance).Count > 0)
            {
                return;
            }

            var normalOptions = GenerateNormalOptions(__instance, runState);
            if (normalOptions == null)
            {
                return;
            }

            NormalPhaseByEvent.Add(__instance, new NormalNeowPhase());
            __result = normalOptions;
            Log.Info("MoreBossNeowModifier opened normal Neow blessings directly because there were no modifier choices.");
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to open initial normal Neow blessings: {ex}");
        }
    }

    [HarmonyPatch(typeof(Neow), "OnModifierOptionSelected")]
    [HarmonyPostfix]
    public static void OpenNormalOptionsAfterAllModifierOptions(
        Neow __instance,
        int index,
        ref Task __result)
    {
        if (!TryGetActiveRunState(out var runState) ||
            NormalPhaseByEvent.TryGetValue(__instance, out _))
        {
            return;
        }

        __result = OpenNormalOptionsAfterModifierTask(__instance, index, runState, __result);
    }

    private static async Task OpenNormalOptionsAfterModifierTask(
        Neow neow,
        int index,
        IRunState runState,
        Task modifierTask)
    {
        await modifierTask;
        if (index + 1 < ModifierOptionsRef(neow).Count || NormalPhaseByEvent.TryGetValue(neow, out _))
        {
            return;
        }

        var normalOptions = GenerateNormalOptions(neow, runState);
        if (normalOptions == null)
        {
            return;
        }

        NormalPhaseByEvent.Add(neow, new NormalNeowPhase());
        IsFinishedRef(neow) = false;
        SetEventStateMethod.Invoke(neow, [neow.InitialDescription, normalOptions]);
        Log.Info("MoreBossNeowModifier opened normal Neow blessings after all custom Neow choices resolved.");
    }

    private static IReadOnlyList<EventOption>? GenerateNormalOptions(Neow neow, IRunState runState)
    {
        var modifierOverride = ModifierListOverride.TryCreate(runState);
        if (modifierOverride == null)
        {
            return null;
        }

        try
        {
            _generatingNormalOptions = true;
            return GenerateInitialOptionsMethod.Invoke(neow, []) as IReadOnlyList<EventOption>;
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            Log.Error($"Failed to generate normal Neow options: {ex.InnerException}");
            return null;
        }
        finally
        {
            _generatingNormalOptions = false;
            modifierOverride.Restore();
        }
    }

    private static bool TryGetActiveRunState(out IRunState runState)
    {
        runState = null!;
        try
        {
            var current = RunManager.Instance?.DebugOnlyGetState();
            if (current == null ||
                current.CurrentActIndex != 0 ||
                !current.Modifiers.Any(modifier => modifier is MoreBossNeowModifier))
            {
                return false;
            }

            runState = current;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private sealed class NormalNeowPhase;

    public sealed class ModifierListOverride
    {
        private readonly object _runState;
        private readonly IList<ModifierModel>? _mutableList;
        private readonly IReadOnlyList<ModifierModel> _originalModifiers;
        private readonly PropertyInfo? _property;
        private readonly FieldInfo? _field;
        private bool _restored;

        private ModifierListOverride(
            object runState,
            IReadOnlyList<ModifierModel> originalModifiers,
            IList<ModifierModel>? mutableList,
            PropertyInfo? property,
            FieldInfo? field)
        {
            _runState = runState;
            _originalModifiers = originalModifiers;
            _mutableList = mutableList;
            _property = property;
            _field = field;
        }

        public static ModifierListOverride? TryCreate(IRunState runState)
        {
            var original = runState.Modifiers.ToList();
            if (runState.Modifiers is IList<ModifierModel> mutableList && !mutableList.IsReadOnly)
            {
                mutableList.Clear();
                return new ModifierListOverride(runState, original, mutableList, null, null);
            }

            var runStateType = runState.GetType();
            var property = AccessTools.Property(runStateType, "Modifiers");
            var emptyModifiers = new List<ModifierModel>();
            if (property?.SetMethod != null && property.PropertyType.IsInstanceOfType(emptyModifiers))
            {
                property.SetValue(runState, emptyModifiers);
                return new ModifierListOverride(runState, original, null, property, null);
            }

            var field = AccessTools.Field(runStateType, "<Modifiers>k__BackingField") ??
                        AccessTools.Field(runStateType, "_modifiers");
            if (field != null && field.FieldType.IsInstanceOfType(emptyModifiers))
            {
                field.SetValue(runState, emptyModifiers);
                return new ModifierListOverride(runState, original, null, null, field);
            }

            Log.Warn("MoreBossNeowModifier could not temporarily override RunState.Modifiers.");
            return null;
        }

        public void Restore()
        {
            if (_restored)
            {
                return;
            }

            _restored = true;
            if (_mutableList != null)
            {
                foreach (var modifier in _originalModifiers)
                {
                    _mutableList.Add(modifier);
                }
            }
            else if (_property?.SetMethod != null)
            {
                _property.SetValue(_runState, _originalModifiers.ToList());
            }
            else
            {
                _field?.SetValue(_runState, _originalModifiers.ToList());
            }

            Log.Info("MoreBossNeowModifier restored custom modifiers after Neow generated options.");
        }
    }
}
