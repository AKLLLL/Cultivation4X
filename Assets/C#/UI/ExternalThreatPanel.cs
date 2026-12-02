using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class ExternalThreatPanel : MonoBehaviour
{
    private enum ThreatPage
    {
        Intelligence,
        Investigation,
        Participants,
        Plan
    }

    public static ExternalThreatPanel Instance;
    public const string DiscoveryEventId = "qingshi_threat_discovered";
    public const string InspectOptionId = "inspect";
    private Button launcher;
    private RectTransform panel;
    private RectTransform content;
    private TMP_Text status;
    private Button confirm;
    private readonly List<string> selectedIds = new List<string>();
    private CombatPlanType selectedPlan = CombatPlanType.HeadOn;
    private ThreatPage currentPage;
    private readonly Dictionary<ThreatPage, Button> pageButtons = new Dictionary<ThreatPage, Button>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (MapTestBootstrap.IsTestScene) return;
        if (FindObjectOfType<ExternalThreatPanel>() == null)
            new GameObject("ExternalThreatPanel").AddComponent<ExternalThreatPanel>();
    }

    private void Awake()
    {
        Instance = this;
        RuntimeUIFactory.Canvas(gameObject, 880);
        launcher = RuntimeUIFactory.Button(transform, "外部威胁");
        RectTransform launchRect = launcher.GetComponent<RectTransform>();
        launchRect.anchorMin = launchRect.anchorMax = new Vector2(0, 1);
        launchRect.pivot = new Vector2(0, 1);
        launchRect.anchoredPosition = new Vector2(175, -15);
        launchRect.sizeDelta = new Vector2(190, 45);
        launcher.onClick.AddListener(Open);

        panel = RuntimeUIFactory.Panel(transform, "ExternalThreat", new Vector2(0.1f, 0.06f), new Vector2(0.9f, 0.94f));
        RuntimeUIFactory.Text(panel, "青石村外部威胁", 30, 48);
        status = RuntimeUIFactory.Text(panel, string.Empty, 17, 48);
        RectTransform tabs = RuntimeUIFactory.TabBar(panel, "ThreatTabs");
        AddPageTab(tabs, ThreatPage.Intelligence, "威胁情报");
        AddPageTab(tabs, ThreatPage.Investigation, "调查");
        AddPageTab(tabs, ThreatPage.Participants, "参战弟子");
        AddPageTab(tabs, ThreatPage.Plan, "处理方案");
        content = RuntimeUIFactory.ScrollContent(panel, "ThreatScroll");
        confirm = RuntimeUIFactory.Button(panel, "确认安排当天应对", 48);
        confirm.onClick.AddListener(ResolveSelectedPlan);
        Button close = RuntimeUIFactory.Button(panel, "关闭");
        close.onClick.AddListener(Close);
        panel.gameObject.SetActive(false);
        launcher.gameObject.SetActive(false);
    }

    private void Start()
    {
        if (PlayerManager.Instance != null) PlayerManager.Instance.OnFoundingChanged += Refresh;
        if (WarehouseManager.Instance != null) WarehouseManager.Instance.OnInventoryChanged += Refresh;
        if (TimeManager.Instance != null) TimeManager.Instance.OnDayPassed += OnDayPassed;
        Refresh();
    }

    private void OnDestroy()
    {
        if (PlayerManager.Instance != null) PlayerManager.Instance.OnFoundingChanged -= Refresh;
        if (WarehouseManager.Instance != null) WarehouseManager.Instance.OnInventoryChanged -= Refresh;
        if (TimeManager.Instance != null) TimeManager.Instance.OnDayPassed -= OnDayPassed;
        if (Instance == this) Instance = null;
    }

    private void Update()
    {
        ActiveThreatState threat = ExternalThreatRules.GetState();
        bool visible = threat != null &&
            (threat.status == ExternalThreatStatus.Scheduled || threat.status == ExternalThreatStatus.Active ||
             threat.status == ExternalThreatStatus.Resolved);
        if (visible)
        {
            launcher.GetComponentInChildren<TMP_Text>().text =
                threat.status == ExternalThreatStatus.Resolved ? "上次威胁记录" :
                threat.status == ExternalThreatStatus.Scheduled ? "威胁预警：青石村" : "外部威胁：青石村";
            if (!launcher.gameObject.activeSelf) launcher.gameObject.SetActive(true);
        }
        else if (launcher.gameObject.activeSelf)
        {
            launcher.gameObject.SetActive(false);
        }
    }

    private void Open()
    {
        Refresh();
        if (UIManager.Instance != null) UIManager.Instance.OpenPanel(panel.gameObject, CloseInternal);
        else panel.gameObject.SetActive(true);
    }

    public void OpenFromSectLayout() => Open();

    public static bool TryOpenFromEvent(string eventId, string optionId)
    {
        if (eventId != DiscoveryEventId || optionId != InspectOptionId)
            return false;
        ExternalThreatPanel target = Instance;
        if (target == null)
            target = new GameObject("ExternalThreatPanel").AddComponent<ExternalThreatPanel>();
        if (target == null) return false;
        target.Open();
        return true;
    }

    private void Close()
    {
        if (UIManager.Instance != null) UIManager.Instance.ClosePanel(panel.gameObject);
        else CloseInternal();
    }

    private void CloseInternal() => panel.gameObject.SetActive(false);

    private void OnDayPassed(int _) => Refresh();

    private void Refresh()
    {
        if (content == null) return;
        for (int i = content.childCount - 1; i >= 0; i--)
            Destroy(content.GetChild(i).gameObject);
        RefreshPageTabs();

        ActiveThreatState threat = ExternalThreatRules.GetState();
        ExternalThreatDefinition definition = threat == null ? null : ExternalThreatRules.GetDefinition(threat.threatId);
        if (threat == null || definition == null)
        {
            RuntimeUIFactory.Text(content, "当前没有已知外部威胁。", 18, 60);
            status.text = string.Empty;
            confirm.gameObject.SetActive(false);
            return;
        }
        if (threat.status == ExternalThreatStatus.Resolved)
        {
            ShowResolution(threat, definition);
            return;
        }
        if (threat.status != ExternalThreatStatus.Active && threat.status != ExternalThreatStatus.Scheduled)
        {
            RuntimeUIFactory.Text(content, "村民尚未确认威胁的具体方向。", 18, 60);
            status.text = string.Empty;
            confirm.gameObject.SetActive(false);
            return;
        }

        bool investigating = ExternalThreatRules.IsInvestigationRunning();
        if (threat.responseDay >= 0)
        {
            status.text = $"已安排第 {threat.responseDay} 天{PlanName(threat.selectedPlan)}；参战者占用当天，日结后查看结果。";
            confirm.gameObject.SetActive(false);
            if (currentPage == ThreatPage.Intelligence) ShowIntelligence(threat, definition);
            else if (currentPage == ThreatPage.Investigation) ShowInvestigation(threat, definition, investigating);
            else ShowSubmittedResponse(threat, definition);
            return;
        }

        selectedIds.RemoveAll(id =>
        {
            NPCRuntime npc = NPCManager.Instance?.GetRuntime(id);
            return npc == null || !npc.CanDispatch();
        });
        status.text = threat.status == ExternalThreatStatus.Scheduled
            ? $"预计第 {threat.scheduledDay} 天兽群逼近。现在可调查、补足材料并修炼，逼近后安排应对。"
            : investigating ? "调查正在进行；仍可安排其他弟子应对，执行前将使用最新情报。" :
              threat.intelligence >= 100 ? "情报完整。确认方案后在当日日结应对，参战占用当天。" :
              "可继续调查，或按当前情报安排当日应对。参战占用当天。";
        confirm.gameObject.SetActive(false);

        if (currentPage == ThreatPage.Intelligence)
            ShowIntelligence(threat, definition);
        else if (currentPage == ThreatPage.Investigation)
            ShowInvestigation(threat, definition, investigating);
        else if (currentPage == ThreatPage.Participants)
            ShowParticipants();
        else
            ShowPlans(threat, definition);
    }

    private void ShowIntelligence(ActiveThreatState threat, ExternalThreatDefinition definition)
    {
        RuntimeUIFactory.Text(content, BuildThreatDetails(threat, definition), 18, 180);
        RuntimeUIFactory.Text(content, definition.description, 18, 80);
    }

    private void ShowInvestigation(ActiveThreatState threat, ExternalThreatDefinition definition, bool investigating)
    {
        RuntimeUIFactory.Text(content, "调查威胁（2天，仅允许一项）", 20, 36);
        foreach (NPCRuntime npc in IdleLivingNpcs())
        {
            NPCRuntime captured = npc;
            Button investigate = RuntimeUIFactory.Button(content,
                $"派遣 {Name(npc)} 调查　智力 {npc.Intelligence}　预计情报 +{Mathf.Clamp(10 + npc.Intelligence, 15, 30)}", 44);
            investigate.interactable = !investigating && threat.intelligence < 100;
            investigate.onClick.AddListener(() =>
            {
                MissionManager.Instance?.TriggerMission(definition.investigationMissionId, captured);
                Refresh();
            });
        }
        if (!IdleLivingNpcs().Any())
            RuntimeUIFactory.Text(content, "暂无可派遣调查的弟子。", 18, 42);
    }

    private void ShowParticipants()
    {
        RuntimeUIFactory.Text(content, $"参战弟子（已选 {selectedIds.Count}/3）", 20, 36);
        foreach (NPCRuntime npc in IdleLivingNpcs())
        {
            NPCRuntime captured = npc;
            bool selected = selectedIds.Contains(npc.CharacterId);
            Button participant = RuntimeUIFactory.Button(content,
                $"{(selected ? "●" : "○")} {Name(npc)}　战力 {CharacterCapabilityRules.CalculateCombatPower(npc)}" +
                $"（修炼贡献 {CharacterCapabilityRules.CalculateCultivationCombatPower(npc)}）", 44);
            participant.onClick.AddListener(() => ToggleParticipant(captured.CharacterId));
        }
        if (!IdleLivingNpcs().Any())
            RuntimeUIFactory.Text(content, "暂无可参战弟子。", 18, 42);
    }

    private void ShowPlans(ActiveThreatState threat, ExternalThreatDefinition definition)
    {
        RuntimeUIFactory.Text(content, "处理方案", 20, 36);
        RuntimeUIFactory.Text(content, "参战占用当天。确认后不可撤销；防御材料在实际执行时扣除，届时缺料或人员失效会取消整条安排。", 17, 68);
        AddPlanButton(CombatPlanType.HeadOn, "正面迎击｜准备修正 1.00");
        AddPlanButton(CombatPlanType.SimpleDefense,
            $"简单防御｜预计基础材料×{definition.defenseMaterialCost}，尚未扣除");
        AddPlanButton(CombatPlanType.RetreatToCave, "退守洞府｜人口-10 / 劳动力-20 / 关系-20");

        RuntimeUIFactory.Text(content, PreparationStatus(definition, selectedPlan), 17, 48);
        RuntimeUIFactory.Text(content, PreviewText(SelectedNpcs(), selectedPlan), 18, 70);

        confirm.gameObject.SetActive(true);
        confirm.interactable = ExternalThreatRules.CanRespond(SelectedNpcs(), selectedPlan, out string reason);
        if (!confirm.interactable) RuntimeUIFactory.Text(content,
            threat.status == ExternalThreatStatus.Scheduled ? "兽群尚未逼近，可先调查和备料；激活后才能安排当天应对。" : reason,
            17, 48);
    }

    private void ShowSubmittedResponse(ActiveThreatState threat, ExternalThreatDefinition definition)
    {
        RuntimeUIFactory.Text(content, $"已安排：第 {threat.responseDay} 天 · {PlanName(threat.selectedPlan)}", 22, 42);
        foreach (string id in threat.selectedCharacterIds)
        {
            NPCRuntime npc = NPCManager.Instance?.GetRuntime(id);
            RuntimeUIFactory.Text(content, npc == null ? $"人员引用失效：{id}" :
                $"{Name(npc)} · 占用当天 · 战力 {npc.CombatPower}（修炼贡献 {CharacterCapabilityRules.CalculateCultivationCombatPower(npc)}）",
                18, 42);
        }
        if (threat.selectedPlan == CombatPlanType.RetreatToCave)
            RuntimeUIFactory.Text(content, "退守不占用弟子、没有防御材料费用，日结后需恢复村庄关系与劳力。", 18, 70);
        else
            RuntimeUIFactory.Text(content, "安排已确认，不可撤销。人员失效或材料不足会整条取消；当天仍用于准备，不补做修炼。", 18, 70);
        RuntimeUIFactory.Text(content, PreparationStatus(definition, threat.selectedPlan), 18, 52);
        RuntimeUIFactory.Text(content, PreviewText(threat.selectedCharacterIds.Select(id => NPCManager.Instance?.GetRuntime(id)),
            threat.selectedPlan), 18, 70);
    }

    private static string PreparationStatus(ExternalThreatDefinition definition, CombatPlanType plan)
    {
        if (plan != CombatPlanType.SimpleDefense) return "本方案无防御材料费用。";
        int available = WarehouseManager.Instance?.GetItemCount(FacilityRules.BasicMaterialId) ?? 0;
        return $"预计消耗基础材料×{definition.defenseMaterialCost}，尚未扣除。当前库存 {available}，" +
            (available >= definition.defenseMaterialCost ? "材料充足；执行前仍需保留所需数量。" : "材料不足，需在日结前补足。");
    }

    private static string PreviewText(IEnumerable<NPCRuntime> participants, CombatPlanType plan)
    {
        if (plan == CombatPlanType.RetreatToCave) return "预计：退守洞府，不进行战斗。";
        CombatResolution preview = ExternalThreatRules.Preview(participants, plan);
        if (preview == null) return "预计结果：参战人员需完整、空闲且健康。";
        return $"按当前能力与情报预计：队伍战力 {preview.partyPower}，{ExternalThreatRules.ResultName(preview.resultTier)}" +
            (preview.retreatAttempted ? $"，撤退{(preview.retreatSucceeded ? "成功" : "失败")}" : string.Empty) +
            "。实际结果以执行时的人员、情报和材料为准。";
    }

    private void AddPageTab(Transform tabs, ThreatPage page, string label)
    {
        Button button = RuntimeUIFactory.TabButton(tabs, label, currentPage == page);
        pageButtons[page] = button;
        button.onClick.AddListener(() =>
        {
            if (currentPage == page) return;
            currentPage = page;
            Refresh();
        });
    }

    private void RefreshPageTabs()
    {
        foreach (KeyValuePair<ThreatPage, Button> item in pageButtons)
        {
            if (item.Value == null) continue;
            item.Value.GetComponent<Image>().color = item.Key == currentPage
                ? new Color(0.55f, 0.36f, 0.13f, 1f)
                : new Color(0.20f, 0.17f, 0.13f, 1f);
        }
    }

    private string BuildThreatDetails(ActiveThreatState threat, ExternalThreatDefinition definition)
    {
        StringBuilder text = new StringBuilder();
        text.AppendLine(definition.name);
        text.AppendLine(threat.status == ExternalThreatStatus.Scheduled
            ? $"情报 {threat.intelligence}/100　预警：第 {threat.scheduledDay} 天兽群逼近"
            : $"情报 {threat.intelligence}/100　下次冲击：第 {threat.nextRaidDay} 天");
        text.AppendLine(threat.intelligence >= 25 ? $"敌人类型：{definition.enemyType}" : "敌人类型：尚未确认");
        if (threat.intelligence >= 50)
            text.AppendLine($"威胁战力：{definition.threatPower}　我方取得先手修正 1.10");
        if (threat.intelligence >= 75)
        {
            float defense = PlayerManager.Instance?.HasFacility(FacilityType.ProtectionArray) == true ? 1.25f : 1.2f;
            text.AppendLine($"情报修正 {1f + 0.0025f * threat.intelligence:0.00}　正面 1.00　简单防御 {defense:0.00}（材料×{definition.defenseMaterialCost}）");
        }
        return text.ToString();
    }

    private void ShowResolution(ActiveThreatState threat, ExternalThreatDefinition definition)
    {
        confirm.gameObject.SetActive(false);
        ThreatResolutionRecord record = threat.resolution;
        if (record == null)
        {
            RuntimeUIFactory.Text(content, $"{definition.name}\n提前清理兽巢，已预防本次威胁。村庄关系与劳力仍需维持。", 18, 80);
            status.text = "威胁已提前预防。";
            return;
        }
        status.text = "该威胁已经永久解决。";
        if (currentPage == ThreatPage.Intelligence)
        {
            RuntimeUIFactory.Text(content,
                $"{definition.name}｜第 {record.day} 天解决\n最终情报：{threat.intelligence}/100\n累计冲击：{threat.raidCount} 次",
                18, 110);
            RuntimeUIFactory.Text(content, definition.description, 18, 80);
            return;
        }
        if (currentPage == ThreatPage.Investigation)
        {
            RuntimeUIFactory.Text(content,
                $"调查结果\n最终情报：{threat.intelligence}/100\n敌人类型：{definition.enemyType}\n威胁战力：{definition.threatPower}",
                18, 110);
            return;
        }
        if (currentPage == ThreatPage.Participants)
        {
            List<string> participantIds = record.participantIds ?? new List<string>();
            RuntimeUIFactory.Text(content, $"参战弟子（{participantIds.Count}）", 20, 36);
            foreach (string id in participantIds)
            {
                NPCRuntime npc = NPCManager.Instance?.GetRuntime(id);
                RuntimeUIFactory.Text(content, npc == null ? id : Name(npc), 18, 38);
            }
            if (participantIds.Count == 0)
                RuntimeUIFactory.Text(content, "本次选择退守洞府，没有弟子直接参战。", 18, 52);
            return;
        }

        StringBuilder text = new StringBuilder();
        text.AppendLine($"{definition.name}｜第 {record.day} 天解决");
        text.AppendLine(record.narrative);
        text.AppendLine($"方案：{PlanName(record.plan)}");
        if (record.combat != null)
        {
            text.AppendLine($"队伍战力 {record.combat.partyPower} / 威胁战力 {record.combat.threatPower}");
            text.AppendLine($"第一次交手 {record.combat.firstExchangeRatio:0.00} / 最终 {record.combat.finalRatio:0.00}");
            text.AppendLine($"结果：{ExternalThreatRules.ResultName(record.combat.resultTier)}" +
                (record.combat.retreatAttempted ? $"，撤退{(record.combat.retreatSucceeded ? "成功" : "失败")}" : string.Empty));
        }
        text.AppendLine($"青石村实际变化：人口 {Signed(record.populationChange)}，劳动力 {Signed(record.laborChange)}，关系 {Signed(record.relationChange)}");
        RuntimeUIFactory.Text(content, text.ToString(), 18, 260);
    }

    private void AddPlanButton(CombatPlanType plan, string label)
    {
        Button button = RuntimeUIFactory.Button(content, $"{(selectedPlan == plan ? "●" : "○")} {label}", 44);
        button.onClick.AddListener(() => { selectedPlan = plan; Refresh(); });
    }

    private void ToggleParticipant(string characterId)
    {
        if (selectedIds.Contains(characterId)) selectedIds.Remove(characterId);
        else if (selectedIds.Count < 3) selectedIds.Add(characterId);
        Refresh();
    }

    private void ResolveSelectedPlan()
    {
        bool submitted = ExternalThreatRules.TrySubmitResponse(SelectedNpcs(), selectedPlan, out string reason);
        Refresh();
        if (!submitted) status.text = reason;
    }

    private IEnumerable<NPCRuntime> IdleLivingNpcs() =>
        NPCManager.Instance == null ? Enumerable.Empty<NPCRuntime>() :
        NPCManager.Instance.GetLivingNPC().Where(item => item.CanDispatch())
            .OrderBy(item => item.CharacterId, StringComparer.Ordinal);

    private IEnumerable<NPCRuntime> SelectedNpcs() =>
        selectedIds.Select(id => NPCManager.Instance?.GetRuntime(id)).Where(item => item != null);

    private static string Name(NPCRuntime npc) => npc.Character?.displayName ?? npc.Data?.npcName ?? "未知弟子";
    private static string Signed(int value) => value >= 0 ? "+" + value : value.ToString();
    private static string PlanName(CombatPlanType plan) =>
        plan == CombatPlanType.HeadOn ? "正面迎击" : plan == CombatPlanType.SimpleDefense ? "简单防御" : "退守洞府";
}
