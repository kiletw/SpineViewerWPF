using System;
using System.Collections.Generic;
using System.Linq;
#if SPINE_V43
using Spine;
namespace SpineRuntime.V43;
#elif SPINE_V42
using Spine;
namespace SpineRuntime.V42;
#elif SPINE_V40
using Spine4_0_64;
namespace SpineRuntime.V40;
#elif SPINE_LEGACY
#if SPINE_RUNTIME_2108
using Spine2_1_08;
#elif SPINE_RUNTIME_2125
using Spine2_1_25;
#elif SPINE_RUNTIME_3107
using Spine3_1_07;
#elif SPINE_RUNTIME_32XX
using Spine3_2_xx;
#elif SPINE_RUNTIME_3402
using Spine3_4_02;
#elif SPINE_RUNTIME_3551
using Spine3_5_51;
#elif SPINE_RUNTIME_3632
using Spine3_6_32;
#elif SPINE_RUNTIME_3639
using Spine3_6_39;
#elif SPINE_RUNTIME_3653
using Spine3_6_53;
#elif SPINE_RUNTIME_3794
using Spine3_7_94;
#elif SPINE_RUNTIME_3895
using Spine3_8_95;
#elif SPINE_RUNTIME_4031
using Spine4_0_31;
#else
#error A legacy Spine namespace symbol is required.
#endif
namespace SpineRuntime.Legacy;
#else
using Spine;
namespace SpineRuntime.V41;
#endif

// TASK-083: applies one or more named skins to a skeleton without a skin. Several
// skins are merged in order, so a later skin wins where two fill the same slot
// placeholder. The attachments are shared, not copied, so deform keys still apply.
// Linked into every adapter; one instance belongs to one render session.
internal sealed class SkinCombiner
{
    private string[] names = Array.Empty<string>();
    private Skin combined;

    public void Apply(Skeleton skeleton, IReadOnlyList<string> requested)
    {
        if (requested.Count == 1)
        {
            skeleton.SetSkin(requested[0]);
            return;
        }
        if (combined is null || !names.SequenceEqual(requested, StringComparer.Ordinal))
        {
            combined = Combine(skeleton.Data, requested);
            names = requested.ToArray();
        }
        skeleton.SetSkin(combined);
    }

    private static Skin Combine(SkeletonData data, IReadOnlyList<string> requested)
    {
        var result = new Skin("combined");
        foreach (var name in requested)
        {
            var skin = data.FindSkin(name) ?? throw new ArgumentException($"Skin not found: {name}");
#if SPINE_LEGACY && !SPINE_RUNTIME_3895 && !SPINE_RUNTIME_4031
            // Before 3.8 a skin holds only attachments and has no AddSkin.
            for (var slot = 0; slot < data.Slots.Count; slot++)
            {
                var placeholders = new List<string>();
                skin.FindNamesForSlot(slot, placeholders);
                foreach (var placeholder in placeholders)
                    result.AddAttachment(slot, placeholder, skin.GetAttachment(slot, placeholder));
            }
#else
            result.AddSkin(skin);
#endif
        }
        return result;
    }
}
