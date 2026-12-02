using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

namespace Cultivation4X.WorldMap
{
    /// <summary>只读内容目录；区域的进度与部门引用仍只保存在 WorldMapProgressState。</summary>
    public static class SectFunctionalZoneCatalog
    {
        public const string ResourcePath = "Configs/FunctionalZones";
        public const string DefaultDefinitionId = "herb_qingling_zone";
        private static IReadOnlyList<SectFunctionalZoneDefinition> definitions;

        public static IReadOnlyList<SectFunctionalZoneDefinition> All
        {
            get
            {
                if (definitions == null) definitions = Load();
                return definitions;
            }
        }

        public static SectFunctionalZoneDefinition Get(string id) => string.IsNullOrWhiteSpace(id)
            ? null : All.FirstOrDefault(definition => definition.id == id);

        private static IReadOnlyList<SectFunctionalZoneDefinition> Load()
        {
            List<SectFunctionalZoneDefinition> result = new List<SectFunctionalZoneDefinition>();
            HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (TextAsset asset in Resources.LoadAll<TextAsset>(ResourcePath).OrderBy(item => item.name, StringComparer.Ordinal))
            {
                try
                {
                    SectFunctionalZoneDefinition definition = JsonConvert.DeserializeObject<SectFunctionalZoneDefinition>(asset.text);
                    if (definition == null || string.IsNullOrWhiteSpace(definition.id) || !ids.Add(definition.id))
                    {
                        Debug.LogError("功能区定义为空、缺少ID或重复：" + asset.name);
                        continue;
                    }
                    result.Add(definition);
                }
                catch (JsonException exception)
                { Debug.LogError("功能区定义无法解析：" + asset.name + "，" + exception.Message); }
            }
            return result.OrderBy(item => item.id, StringComparer.Ordinal).ToList().AsReadOnly();
        }
    }
}
