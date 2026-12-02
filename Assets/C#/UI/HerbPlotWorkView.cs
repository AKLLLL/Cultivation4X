using Cultivation4X.WorldMap;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>药圃行动卡中的阶段图、宗务进度和下一步，均为只读展示。</summary>
public sealed class HerbPlotWorkView : MonoBehaviour
{
    [SerializeField] private Image[] plots;
    [SerializeField] private TMP_Text[] stages;
    [SerializeField] private RectTransform fill;
    [SerializeField] private TMP_Text work;
    [SerializeField] private TMP_Text next;
    private static HerbPlotWorkView template;

    internal static void Show(Transform parent, SectFunctionalZoneState zone)
    {
        if (!SectFunctionalZoneRules.TryGetDefinition(zone, out var definition, out _)) return;
        if (template == null) template = Resources.Load<HerbPlotWorkView>("Prefab/UI/HerbPlotWork");
        if (template == null) return;
        var view = Instantiate(template, parent, false);
        int current = (int)zone.stage;
        if (WorldMapSession.Current?.generationSettings?.IsSectOpening == true)
        {
            view.stages[0].text = "开田";
            view.stages[1].text = zone.definitionId == SectFunctionalZoneRules.NingluZoneId ? "移栽" : "试种";
            current = zone.stage == FunctionalZoneStage.ClearingWithLabor ? 0 :
                zone.stage == FunctionalZoneStage.Operational ? 2 : 1;
        }
        else if (zone.definitionId == SectFunctionalZoneRules.NingluZoneId)
        {
            view.stages[0].text = "留种";
            view.stages[1].text = "照料";
            view.stages[2].text = "采收";
            if (zone.stage == FunctionalZoneStage.Operational)
                current = zone.harvestProgress >= definition.harvestWork ? 2 : 1;
        }
        for (int i = 0; i < view.plots.Length; i++)
        {
            bool active = i == current;
            view.plots[i].color = active ? Color.white : new Color(.68f, .73f, .68f, .60f);
            view.stages[i].fontStyle = active ? FontStyles.Bold : FontStyles.Normal;
            view.stages[i].color = active ? new Color(1f, .85f, .55f) : new Color(.74f, .79f, .73f);
        }
        float fraction = SectFunctionalZoneRules.WorkFraction(zone);
        view.fill.anchorMax = new Vector2(fraction, 1f);
        view.work.text = SectFunctionalZoneRules.ProgressText(zone);
        switch (zone.stage)
        {
            case FunctionalZoneStage.ClearingWithLabor:
                view.next.text = zone.definitionId == SectFunctionalZoneRules.NingluZoneId
                    ? $"劳力 {SectFunctionalZoneRules.ClearingLabor} 人 · 已留种株" : "完工后可试种";
                break;
            case FunctionalZoneStage.Planned:
                view.next.text = SectFunctionalZoneRules.IsPendingTransplant(zone) ? "预留 1 株 · 宗务日移栽" : "待宗务开垦";
                break;
            case FunctionalZoneStage.Developing:
                view.next.text = "待宗务试种";
                break;
            case FunctionalZoneStage.Operational:
                view.next.text = SectFunctionalZoneRules.RequiredEffect(zone) == definition.harvestEffectId
                    ? "待宗务采收" : "待宗务照料";
                break;
        }
    }
}
