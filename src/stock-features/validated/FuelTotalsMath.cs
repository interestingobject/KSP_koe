using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;

internal static class FuelTotalsMath
{
    private static readonly Func<List<PartResource>, PartResource[]> ReadItems = Bind();
    internal static bool Available { get { return ReadItems != null; } }

    private static Func<List<PartResource>, PartResource[]> Bind()
    {
        var list = typeof(List<PartResource>);
        var field = list.GetField("_items", BindingFlags.Instance | BindingFlags.NonPublic);
        if (field == null || field.FieldType != typeof(PartResource[])) return null;
        var method = new DynamicMethod("ReadFuelTotalItems", typeof(PartResource[]), new[] { list }, list, true);
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, field);
        il.Emit(OpCodes.Ret);
        return (Func<List<PartResource>, PartResource[]>)method.CreateDelegate(typeof(Func<List<PartResource>, PartResource[]>));
    }

    internal static void Accumulate(PartSet.ResourcePrioritySet resources, bool pulling, ref double amount, ref double capacity)
    {
        if (resources == null) return;
        var lists = resources.lists;
        for (int i = lists.Count - 1; i >= 0; i--)
        {
            var list = lists[i];
            int count = list.Count;
            var entries = ReadItems(list);
            if (pulling)
            {
                while (count-- > 0)
                {
                    var resource = entries[count];
                    amount += resource.amount;
                    capacity += resource.maxAmount;
                }
            }
            else
            {
                while (count-- > 0)
                {
                    var resource = entries[count];
                    amount += resource.maxAmount - resource.amount;
                    capacity += resource.maxAmount;
                }
            }
        }
    }
}
