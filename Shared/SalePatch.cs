using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace CookiesShared
{
    // v81 adds two prices. Only the second, ordinary scrap branch is eligible.
    // Keep both mods independent. The sign patch is ordered after the gift patch.
    internal static class SalePatch
    {
        internal static IEnumerable<CodeInstruction> Apply(IEnumerable<CodeInstruction> instructions,
            MethodInfo adjust, bool sign, out bool active)
        {
            var code = new List<CodeInstruction>(instructions);
            active = false;
            var value = AccessTools.Field(typeof(GrabbableObject), "scrapValue");
            var counter = AccessTools.Field(typeof(DepositItemsDesk), "itemsOnCounter");
            var getter = AccessTools.PropertyGetter(typeof(List<GrabbableObject>), "Item");
            int match = -1;
            for (int i = 6; i + 3 < code.Count; ++i)
            {
                var op = code[i];
                bool afterGift = sign && op.opcode == OpCodes.Call && op.operand is MethodInfo method &&
                    method.Name == "SaleValue" && method.DeclaringType?.FullName == "CookiesGift.GoldenSale" &&
                    method.ReturnType == typeof(int) && method.GetParameters().Length == 1 &&
                    method.GetParameters()[0].ParameterType == typeof(GrabbableObject);
                if ((!afterGift && !op.LoadsField(value)) ||
                    !code[i-1].Calls(getter) || !code[i-2].IsLdloc() || !code[i-3].LoadsField(counter) ||
                    !code[i-4].IsLdarg(0) || !code[i-5].IsLdloc() ||
                    code[i-6].opcode.FlowControl != FlowControl.Branch ||
                    code[i+1].opcode != OpCodes.Add || !code[i+2].IsStloc() ||
                    !(code[i-6].operand is Label end) || !code[i+3].labels.Contains(end)) continue;
                if (match >= 0) { match = -1; break; }
                match = i;
            }
            if (match < 0 || adjust == null)
            {
                ClientRuntime.WarnOnce("Unrecognized Company sale calculation. Using normal prices.");
                return code;
            }
            var read = code[match];
            if (sign)
            {
                code.Insert(match, new CodeInstruction(OpCodes.Dup).MoveLabelsFrom(read));
                code.Insert(match + 2, new CodeInstruction(OpCodes.Call, adjust));
            }
            else
            {
                read.opcode = OpCodes.Call;
                read.operand = adjust;
            }
            active = true;
            return code;
        }
    }
}
