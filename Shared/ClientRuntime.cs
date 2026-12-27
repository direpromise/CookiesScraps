using System;
using System.IO;
using System.Reflection;
using BepInEx.Logging;
using GameNetcodeStuff;
using HarmonyLib;

namespace CookiesShared
{
    internal static class ClientRuntime
    {
        internal static bool Playing(PlayerControllerB player) =>
            player && player.isPlayerControlled && !player.isPlayerDead && !player.spectatedPlayerScript;

        internal static PlayerControllerB Local
        {
            get
            {
                var round = StartOfRound.Instance;
                var player = round ? round.localPlayerController : null;
                return Playing(player) && player.IsOwner ? player : null;
            }
        }

        internal static string FileName(string value, string fallback)
        {
            if (string.IsNullOrWhiteSpace(value) || value == "." || value == ".." ||
                value.EndsWith(".", StringComparison.Ordinal) || value != value.Trim() ||
                value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                value.IndexOf('/') >= 0 || value.IndexOf('\\') >= 0) return fallback;
            return value;
        }

        // Resolve once at startup. Skip a feature if a game update changes the
        // type/position of an argument it consumes, or adds an ambiguous overload.
        internal static bool Hook(Harmony harmony, ManualLogSource log, Type target, string name,
            Type handler, string method, bool prefix = false, Type[] signature = null)
        {
            try
            {
                const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
                MethodInfo original = signature == null ? target.GetMethod(name, flags) :
                    target.GetMethod(name, flags, null, signature, null);
                var patch = handler.GetMethod(method, flags);
                if (original == null || patch == null || original.ContainsGenericParameters)
                    throw new MissingMethodException();
                var args = original.GetParameters();
                foreach (var param in patch.GetParameters())
                {
                    string key = param.Name;
                    Type type = param.ParameterType;
                    if (type.IsByRef) type = type.GetElementType();
                    if (key == "__instance")
                    {
                        if (original.IsStatic || !type.IsAssignableFrom(target)) throw new InvalidOperationException(key);
                    }
                    else if (key == "__result")
                    {
                        if (original.ReturnType != type) throw new InvalidOperationException(key);
                    }
                    else if (key.StartsWith("___", StringComparison.Ordinal))
                    {
                        var field = AccessTools.Field(target, key.Substring(3));
                        if (field == null || field.FieldType != type) throw new MissingFieldException(key);
                    }
                    else if (key.StartsWith("__", StringComparison.Ordinal) && int.TryParse(key.Substring(2), out int i) &&
                        ((uint)i >= (uint)args.Length || args[i].ParameterType != type))
                        throw new InvalidOperationException(key);
                }
                var hook = new HarmonyMethod(patch);
                harmony.Patch(original, prefix: prefix ? hook : null, postfix: prefix ? null : hook);
                return true;
            }
            catch (Exception ex)
            {
                log.LogWarning($"Skipped {target.Name}.{name}. {ex.Message}");
                return false;
            }
        }
    }
}
