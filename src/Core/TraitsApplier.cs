using System.Collections.Generic;
using CyberFish.Sim;

namespace CyberFish.Core
{
    /// <summary>
    /// 把 <see cref="Settings"/> 里逐条鱼的记录同步到活着的鱼身上。
    /// 只改外观/行为参数，不重建鱼群；单独抽出来是为了能被自检直接调用。
    /// </summary>
    internal static class TraitsApplier
    {
        public static void Apply(List<Fish> fish, Settings settings)
        {
            if (fish == null || settings == null) return;
            settings.Normalize();
            for (int i = 0; i < fish.Count; i++)
            {
                Fish f = fish[i];
                if (f == null) continue;
                FishRecord rec = settings.RecordAt(i);
                if (rec == null) continue;

                // 鱼种：单鱼种模式下必须跟随设置里的鱼种，绝不能被空记录/旧记录带成别的鱼
                //（v3.1.2 之前的 bug：RecordAt 新建的空记录 SpeciesId="" 被 Species.ById 兜底成锦鲤，
                // 于是改任意一条鱼的偏好时，所有鱼都被 SetSpecies(锦鲤)，表现为"全部变成同一种鱼"）。
                SpeciesDef spec = ResolveSpecies(rec, settings);
                if (spec != null && (f.Spec == null || f.Spec.Id != spec.Id)) f.SetSpecies(spec);

                string name = Settings.TrimName(rec.Name);
                if (name.Length > 0) f.Name = name;
                if (f.Name == null || f.Name.Length == 0) f.Name = Species.DefaultName(f.Spec, i);
                // FishRecord.Affinity 是 0..100 整数，活鱼 Affinity 是 0..1 浮点。
                f.Affinity = Mathf.Clamp01(rec.Affinity / 100f);

                // 性格/游动/深度/区域/颜色/群游 一次性同步（Sim 侧的 Fish.ApplyTraits）
                f.ApplyTraits(rec);
            }
        }

        private static SpeciesDef ResolveSpecies(FishRecord rec, Settings settings)
        {
            if (!settings.MixedSpecies)
            {
                // 单鱼种：全局鱼种优先
                return Species.ById(settings.Species);
            }

            // 混养：记录里写了合法鱼种才采用，否则保持放养时分配的鱼种
            SpeciesDef spec;
            if (rec != null && !string.IsNullOrEmpty(rec.SpeciesId) && Species.TryById(rec.SpeciesId, out spec))
            {
                return spec;
            }
            return null;
        }
    }
}
