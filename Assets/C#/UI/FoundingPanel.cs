using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class FoundingPanel : MonoBehaviour
{
    private RectTransform panel;
    private RectTransform content;
    private RectTransform candidateTabs;
    private RectTransform candidateFooter;
    private TMP_Text candidateSelectionText;
    private Button candidateConfirmButton;
    private Button launcher;
    private GameObject blocker;
    private TMP_InputField sectNameInput;
    private TMP_Text sectConfirmationFeedback;
    private readonly List<string> selectedCandidateIds = new List<string>();
    private int candidatePage;

    private static readonly string[] RepairMissionIds =
    {
        "founding_repair_spirit_array",
        "founding_repair_protection_array",
        "founding_repair_inheritance_chamber",
        "founding_repair_storage_chamber"
    };

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (MapTestBootstrap.IsTestScene) return;
        if (FindObjectOfType<FoundingPanel>() == null)
            new GameObject("FoundingPanel").AddComponent<FoundingPanel>();
    }

    private void Awake()
    {
        RuntimeUIFactory.Canvas(gameObject, 900);
        blocker = new GameObject("Blocker", typeof(RectTransform), typeof(Image));
        blocker.transform.SetParent(transform, false);
        RectTransform blockerRect = blocker.GetComponent<RectTransform>();
        blockerRect.anchorMin = Vector2.zero;
        blockerRect.anchorMax = Vector2.one;
        blockerRect.offsetMin = blockerRect.offsetMax = Vector2.zero;
        blocker.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.65f);

        launcher = RuntimeUIFactory.Button(transform, "洞府立宗");
        RectTransform launcherRect = launcher.GetComponent<RectTransform>();
        launcherRect.anchorMin = launcherRect.anchorMax = new Vector2(1, 0.5f);
        launcherRect.pivot = new Vector2(1, 0.5f);
        launcherRect.anchoredPosition = new Vector2(-15, 0);
        launcherRect.sizeDelta = new Vector2(150, 45);
        launcher.onClick.AddListener(Open);

        panel = RuntimeUIFactory.Panel(transform, "Founding", new Vector2(0.08f, 0.05f), new Vector2(0.92f, 0.95f));
        var panelLayout = panel.GetComponent<VerticalLayoutGroup>();
        panelLayout.childControlWidth = panelLayout.childControlHeight = true;
        panelLayout.childForceExpandWidth = true;
        content = CreateScrollContent(panel);
        candidateTabs = RuntimeUIFactory.TabBar(content, "CandidateTabs");
        AddCandidateTab(candidateTabs, "前五名", 0);
        AddCandidateTab(candidateTabs, "后五名", 1);
        candidateTabs.gameObject.SetActive(false);
        candidateFooter = CreateCandidateFooter(panel);
        candidateSelectionText = RuntimeUIFactory.Text(candidateFooter, string.Empty, 20, 38);
        candidateConfirmButton = RuntimeUIFactory.Button(candidateFooter, string.Empty, 46);
        candidateConfirmButton.onClick.AddListener(ConfirmCandidateSelection);
        candidateFooter.gameObject.SetActive(false);
        panel.gameObject.SetActive(false);
        launcher.gameObject.SetActive(false);
    }

    private IEnumerator Start()
    {
        while (SaveManager.Instance == null || !SaveManager.Instance.IsInitializationComplete)
            yield return null;

        if (PlayerManager.Instance != null) PlayerManager.Instance.OnFoundingChanged += OnFoundingChanged;
        RefreshVisibility();
    }

    private void OnDestroy()
    {
        if (PlayerManager.Instance != null) PlayerManager.Instance.OnFoundingChanged -= OnFoundingChanged;
    }

    private void OnFoundingChanged()
    {
        RefreshVisibility();
        if (panel.gameObject.activeSelf) Refresh();
    }

    private void RefreshVisibility()
    {
        if (SaveManager.Instance != null && SaveManager.Instance.InitializationFailed)
        {
            blocker.SetActive(true);
            launcher.gameObject.SetActive(false);
            OpenManagedPanel();
            Refresh();
            return;
        }
        FoundingState state = PlayerManager.Instance?.playerData?.founding;
        bool mandatory = state != null && !state.completed &&
                         (state.stage == FoundingStage.CandidateSelection ||
                          state.stage == FoundingStage.TechniqueSelection ||
                          state.stage == FoundingStage.SectConfirmation);
        blocker.SetActive(mandatory);
        launcher.gameObject.SetActive(false);
        if (mandatory)
        {
            OpenManagedPanel();
            Refresh();
        }
        else if (panel.gameObject.activeSelf)
        {
            // 角色创建完成进入 SectPlacement 后，立宗面板必须收起，让选址视图全屏。
            CloseManagedPanel();
        }
    }

    private void Open()
    {
        OpenManagedPanel();
        Refresh();
    }

    public void OpenFromSectLayout()
    {
        OpenManagedPanel();
        Refresh();
    }

    private void Refresh()
    {
        ClearContentDynamicChildren();
        HideCandidateChrome();
        if (SaveManager.Instance != null && SaveManager.Instance.InitializationFailed)
        {
            RuntimeUIFactory.Text(content, "存档读取失败", 30, 50);
            RuntimeUIFactory.Text(content, "为避免覆盖原存档，未创建新游戏。请检查日志和存档文件。", 20, 70);
            return;
        }

        FoundingState state = PlayerManager.Instance?.playerData?.founding;
        if (state == null)
        {
            RuntimeUIFactory.Text(content, "立宗系统尚未初始化。", 22, 48);
            return;
        }

        if (state.stage == FoundingStage.CandidateSelection) ShowCandidates(state);
        else if (state.stage == FoundingStage.TechniqueSelection) ShowTechniques();
        else if (state.stage == FoundingStage.SectConfirmation) ShowSectConfirmation(state);
        else ShowCave(state);
    }

    private void ShowCandidates(FoundingState state)
    {
        bool village = MountainOrders.IsMountain;
        RuntimeUIFactory.Text(content, village ? "选定建寨人手" : "选择三名真传", 32, 50);
        RuntimeUIFactory.Text(content, village
            ? "先选村长，再选两位同行的修炼者。三人均已开窍，将带领村民进山建寨。"
            : "十名少年从青石村结伴入山。选择三名真传，一同开宗立派。", 19, 60);
        candidateTabs.gameObject.SetActive(true);
        candidateFooter.gameObject.SetActive(true);
        string chiefId = selectedCandidateIds.FirstOrDefault();
        string chiefName = state.candidates.FirstOrDefault(person => person.candidateId == chiefId)?.displayName;
        candidateSelectionText.text = village
            ? $"村长　{chiefName ?? "待选"}　　 已选 {selectedCandidateIds.Count}/3"
            : $"已选择 {selectedCandidateIds.Count}/3";
        candidateConfirmButton.GetComponentInChildren<TMP_Text>().text =
            village ? "确认建寨人选" : selectedCandidateIds.Count == 3 ? "确认三名真传" : "请选择三名真传";
        candidateConfirmButton.interactable = selectedCandidateIds.Count == 3;
        RefreshCandidateTabs();

        foreach (FounderCandidateData candidate in state.candidates.Skip(candidatePage * 5).Take(5))
        {
            string personality = TraitDatabase.Instance?.Get(candidate.personalityTraitId)?.displayName ?? candidate.personalityTraitId;
            FoundingFeatureDefinition feature = FoundingRules.GetFeature(candidate.initialFeatureId);
            string featureText = feature?.name ?? candidate.initialFeatureId;
            if (feature?.id == FoundingRules.HerbApprenticeFeature)
                featureText += " · " + feature.description;
            string marker = selectedCandidateIds.Contains(candidate.candidateId) ? "【已选】" : string.Empty;
            if (village && candidate.candidateId == chiefId) marker = "【村长】";
            Button button = RuntimeUIFactory.Button(content,
                $"{marker}{candidate.displayName}　{candidate.age}岁　灵根：{FoundingRules.SpiritRootName(candidate.spiritRoot?.quality ?? SpiritRootQuality.Medium)}\n" +
                $"战力 {CharacterCapabilityRules.CalculateCandidateCombatPower(candidate)}　力量{candidate.attack} 智{candidate.intelligence} 敏{candidate.agility} 体{candidate.physique}\n" +
                $"悟{candidate.comprehension}　战斗悟性{candidate.combatComprehension}　性格：{personality}　特点：{featureText}",
                68);
            button.onClick.AddListener(() =>
            {
                if (!selectedCandidateIds.Remove(candidate.candidateId) && selectedCandidateIds.Count < 3)
                    selectedCandidateIds.Add(candidate.candidateId);
                Refresh();
            });
        }

    }

    private void AddCandidateTab(Transform tabs, string label, int page)
    {
        Button button = RuntimeUIFactory.TabButton(tabs, label, candidatePage == page);
        button.onClick.AddListener(() =>
        {
            if (candidatePage == page) return;
            candidatePage = page;
            Refresh();
        });
    }

    private void ConfirmCandidateSelection()
    {
        if (PlayerManager.Instance == null) return;
        if (!PlayerManager.Instance.ConfirmFounderSelection(selectedCandidateIds, out string reason))
            Debug.LogWarning(reason);
        Refresh();
    }

    private void RefreshCandidateTabs()
    {
        if (candidateTabs == null) return;
        for (int i = 0; i < candidateTabs.childCount; i++)
        {
            Button button = candidateTabs.GetChild(i).GetComponent<Button>();
            if (button == null) continue;
            button.GetComponent<Image>().color = i == candidatePage
                ? new Color(0.55f, 0.36f, 0.13f, 1f)
                : new Color(0.20f, 0.17f, 0.13f, 1f);
        }
    }

    private void HideCandidateChrome()
    {
        if (candidateTabs != null) candidateTabs.gameObject.SetActive(false);
        if (candidateFooter != null) candidateFooter.gameObject.SetActive(false);
    }

    private void ClearContentDynamicChildren()
    {
        if (content == null) return;
        for (int i = content.childCount - 1; i >= 0; i--)
        {
            if (content.GetChild(i) == candidateTabs) continue;
            Destroy(content.GetChild(i).gameObject);
        }
    }

    private static RectTransform CreateCandidateFooter(Transform parent)
    {
        GameObject obj = new GameObject("CandidateFooter", typeof(RectTransform), typeof(VerticalLayoutGroup),
            typeof(ContentSizeFitter), typeof(LayoutElement));
        obj.transform.SetParent(parent, false);
        VerticalLayoutGroup layout = obj.GetComponent<VerticalLayoutGroup>();
        layout.spacing = 5;
        layout.childControlWidth = layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        layout.childControlHeight = true;
        obj.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        LayoutElement element = obj.GetComponent<LayoutElement>();
        element.flexibleHeight = 0;
        return obj.GetComponent<RectTransform>();
    }

    private void ShowTechniques()
    {
        bool village = MountainOrders.IsMountain;
        RuntimeUIFactory.Text(content, village ? "选择初始功法" : "选择古修传承", 32, 50);
        RuntimeUIFactory.Text(content, village ? "为三名建寨修炼者选定初始功法。"
            : "洞府石壁中留下三道完整传承。此选择决定宗门最初的发展方向，确认后不可更改。", 19, 62);
        foreach (TechniqueDefinition technique in TechniqueRules.Catalog.techniques.Where(item => item.category == TechniqueCategory.Main))
        {
            string tags = string.Join("、", (technique.tags ?? new List<string>()).Select(FoundingRules.TechniqueTagName));
            Button button = RuntimeUIFactory.Button(content, $"{technique.name}\n{technique.description}\n标签：{tags}", 86);
            button.onClick.AddListener(() =>
            {
                if (!PlayerManager.Instance.SelectFoundingTechnique(technique.id, out string reason))
                    Debug.LogWarning(reason);
                Refresh();
            });
        }
    }

    private void ShowSectConfirmation(FoundingState state)
    {
        bool village = MountainOrders.IsMountain;
        TechniqueDefinition technique = FoundingRules.GetTechnique(state.selectedTechniqueId);
        Cultivation4X.WorldMap.WorldMap map = Cultivation4X.WorldMap.WorldMapSession.Current;
        Cultivation4X.WorldMap.WorldCell cell = map?.cells != null &&
            state.selectedWorldCellIndex >= 0 && state.selectedWorldCellIndex < map.cells.Length
                ? map.cells[state.selectedWorldCellIndex]
                : null;
        string location = state.selectedWorldCellIndex == -1
            ? (village ? "尚未选择村中心" : "尚未选址，确认后前往世界地图选择")
            : cell == null ? "无效（位置数据异常）"
            : $"{cell.coord.col},{cell.coord.row}　" +
              $"{Cultivation4X.WorldMap.WorldMapCellDetailsFormatter.LandformLabel(cell.landform)}/" +
              $"{Cultivation4X.WorldMap.WorldMapCellDetailsFormatter.BiomeLabel(cell.biome)}";
        string[] names = state.selectedFounderIds.Select(id =>
            state.candidates.FirstOrDefault(candidate => candidate.candidateId == id)?.displayName ?? id).ToArray();
        string people = village ? $"村长　{names.FirstOrDefault()}　　同行修炼者　{string.Join("、", names.Skip(1))}"
            : $"真传弟子：{string.Join("、", names)}";
        RuntimeUIFactory.Text(content, village ? "为村寨命名" : "确认建立宗门", 32, 50);
        RuntimeUIFactory.Text(content,
            $"落点：{location}\n" +
            people + "\n" +
            $"初始功法：{technique?.name ?? "无效"}",
            19, 94);
        sectNameInput = CreateSectNameInput(content, village ? "青溪寨" : "青云宗");
        sectConfirmationFeedback = RuntimeUIFactory.Text(content,
            village ? "寨名需为 2–12 个字符。下一步在山图上选择村中心的位置。"
                : "宗门名称为 2–12 个字符，确认后弟子与功法不可更改。", 17, 42);
        Button confirm = RuntimeUIFactory.Button(content, village ? "前往山中选址" : "确认建立宗门", 46);
        confirm.onClick.AddListener(() =>
        {
            if (PlayerManager.Instance == null) return;
            if (!PlayerManager.Instance.ConfirmSectFounding(sectNameInput?.text, out string reason))
            {
                if (sectConfirmationFeedback != null) sectConfirmationFeedback.text = reason;
                Debug.LogWarning(reason);
                return;
            }
            CloseManagedPanel();
            if (!village) SectWorldInterface.Instance?.OpenSectBrief();
        });
    }

    private static TMP_InputField CreateSectNameInput(Transform parent, string value)
    {
        GameObject root = new GameObject("SectNameInput", typeof(RectTransform), typeof(Image),
            typeof(TMP_InputField), typeof(LayoutElement));
        root.transform.SetParent(parent, false);
        root.GetComponent<Image>().color = new Color(0.12f, 0.10f, 0.08f, 0.95f);
        root.GetComponent<LayoutElement>().preferredHeight = 48f;

        TMP_Text text = RuntimeUIFactory.Text(root.transform, value, 22, 46);
        text.rectTransform.anchorMin = Vector2.zero;
        text.rectTransform.anchorMax = Vector2.one;
        text.rectTransform.offsetMin = new Vector2(12f, 4f);
        text.rectTransform.offsetMax = new Vector2(-12f, -4f);
        text.alignment = TextAlignmentOptions.MidlineLeft;

        TMP_InputField input = root.GetComponent<TMP_InputField>();
        input.textComponent = text;
        input.textViewport = root.GetComponent<RectTransform>();
        input.text = value;
        input.characterLimit = 12;
        return input;
    }

    private void ShowCave(FoundingState state)
    {
        if (MountainOrders.IsMountain)
        {
            RuntimeUIFactory.Text(content, PlayerManager.Instance.playerData.sectName, 32, 50);
            string chiefId = state.village?.economy?.chiefId;
            string chief = string.IsNullOrEmpty(chiefId) ? null : NPCManager.Instance?.GetRuntime(chiefId)?.Character.displayName;
            RuntimeUIFactory.Text(content, $"村长　{chief}\n村民　{state.village.population} 人", 19, 70);
            RuntimeUIFactory.Button(content, "返回山图", 42).onClick.AddListener(CloseManagedPanel);
            return;
        }
        TechniqueDefinition technique = FoundingRules.GetTechnique(state.selectedTechniqueId);
        RuntimeUIFactory.Text(content, "在青石村立足", 32, 50);
        string tags = technique == null ? "无" : string.Join("、", (technique.tags ?? new List<string>()).Select(FoundingRules.TechniqueTagName));
        RuntimeUIFactory.Text(content,
            $"传承：{technique?.name ?? "无效传承"}　标签：{tags}\n" +
            (state.completed ? "在青石村立足已完成，可继续修炼与经营。\n" : "发展目标：供给到账、修复聚灵阵、应用成长、恢复村庄合作。\n") +
            "传承整理与路线设施是可选后续内容，不是本阶段门槛。",
            19, 102);

        RuntimeUIFactory.Text(content, "核心弟子", 24, 38);
        foreach (NPCRuntime npc in NPCManager.Instance?.GetAllNPC() ?? new List<NPCRuntime>())
            RuntimeUIFactory.Text(content, $"{npc.Character.displayName}　战力 {npc.CombatPower}　{npc.State}", 18, 34);

        RuntimeUIFactory.Text(content, "洞府设施", 24, 38);
        foreach (string missionId in RepairMissionIds)
        {
            MissionData repair = MissionManager.Instance?.GetMissionData(missionId);
            if (repair == null || !System.Enum.TryParse(repair.foundingTargetId, out FacilityType facility)) continue;
            bool repairing = MissionManager.Instance.GetActiveMissions().Any(item => item.Data.id == missionId &&
                (item.State == MissionState.Active || item.State == MissionState.WaitingNode));
            string status = PlayerManager.Instance.HasFacility(facility) ? "已修复" : repairing ? "修复中" : "损坏";
            RuntimeUIFactory.Text(content, $"{repair.name}：{status}", 18, 34);
        }

        VillageState village = state.village ?? new VillageState();
        RuntimeUIFactory.Text(content, "青石村", 24, 38);
        RuntimeUIFactory.Text(content,
            $"人口 {village.population}　关系 {village.relation}/100（{VillageRelationName(village.relation)}）　劳动力 {village.totalLabor - village.reservedLabor}/{village.totalLabor}",
            18, 42);
        RuntimeUIFactory.Text(content,
            "宗门已经成立。前往宗门概况查看发展目标，或从地图地点进入已有任务。", 18, 42);
        Button close = RuntimeUIFactory.Button(content, "收起", 42);
        close.onClick.AddListener(CloseManagedPanel);
    }

    private void OpenManagedPanel()
    {
        if (UIManager.Instance != null) UIManager.Instance.OpenPanel(panel.gameObject, CloseInternal);
        else panel.gameObject.SetActive(true);
    }

    private void CloseManagedPanel()
    {
        if (UIManager.Instance != null) UIManager.Instance.ClosePanel(panel.gameObject);
        else CloseInternal();
    }

    private void CloseInternal()
    {
        if (SaveManager.Instance != null && SaveManager.Instance.InitializationFailed)
        {
            blocker.SetActive(true);
            launcher.gameObject.SetActive(false);
            if (UIManager.Instance != null) UIManager.Instance.OpenPanel(panel.gameObject, CloseInternal);
            else panel.gameObject.SetActive(true);
            return;
        }
        panel.gameObject.SetActive(false);
        if (PlayerManager.Instance?.playerData?.founding != null)
        {
            blocker.SetActive(false);
            launcher.gameObject.SetActive(false);
        }
    }

    private static string VillageRelationName(int relation)
    {
        if (relation >= FoundingRules.VillageSupportRelation) return "信赖";
        if (relation >= FoundingRules.VillageFamiliarRelation) return "熟悉";
        return "陌生";
    }

    private static RectTransform CreateScrollContent(RectTransform parent)
    {
        GameObject scrollObject = new GameObject("Scroll", typeof(RectTransform), typeof(Image), typeof(ScrollRect), typeof(LayoutElement));
        scrollObject.transform.SetParent(parent, false);
        scrollObject.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.15f);
        scrollObject.GetComponent<LayoutElement>().flexibleHeight = 1;

        GameObject viewportObject = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(Mask));
        viewportObject.transform.SetParent(scrollObject.transform, false);
        RectTransform viewport = viewportObject.GetComponent<RectTransform>();
        viewport.anchorMin = Vector2.zero;
        viewport.anchorMax = Vector2.one;
        viewport.offsetMin = viewport.offsetMax = Vector2.zero;
        viewportObject.GetComponent<Image>().color = new Color(0, 0, 0, 0.01f);
        viewportObject.GetComponent<Mask>().showMaskGraphic = false;

        GameObject contentObject = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        contentObject.transform.SetParent(viewport, false);
        RectTransform result = contentObject.GetComponent<RectTransform>();
        result.anchorMin = new Vector2(0, 1);
        result.anchorMax = new Vector2(1, 1);
        result.pivot = new Vector2(0.5f, 1);
        result.offsetMin = result.offsetMax = Vector2.zero;
        VerticalLayoutGroup layout = contentObject.GetComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(12, 12, 10, 10);
        layout.spacing = 7;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        contentObject.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        ScrollRect scroll = scrollObject.GetComponent<ScrollRect>();
        scroll.viewport = viewport;
        scroll.content = result;
        scroll.horizontal = false;
        scroll.vertical = true;
        return result;
    }
}
