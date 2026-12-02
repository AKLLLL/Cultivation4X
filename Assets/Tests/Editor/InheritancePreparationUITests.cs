using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Cultivation4X.WorldMap;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

public sealed class InheritancePreparationUITests
{
    private const string MissionId = "founding_inheritance_study";
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly List<Object> created = new List<Object>();
    private PlayerManager player;
    private MissionManager missions;
    private NPCManager npcs;
    private MissionData study;

    [SetUp]
    public void SetUp()
    {
        ClearStatics();
        WorldMapSession.Clear();
        PlayerManager.Instance = player = Add<PlayerManager>();
        player.playerData = new PlayerData
        {
            founding = new FoundingState
            {
                initialized = true, sectCreated = true, stage = FoundingStage.Cave,
                selectedTechniqueId = "qingmu"
            }
        };
        NPCManager.Instance = npcs = Add<NPCManager>();
        npcs.RestoreCharacters(new[] { Character("study_actor"), Character("other_actor") });
        foreach (NPCRuntime npc in npcs.GetAllNPC()) created.Add(npc.Data);
        WarehouseManager.Instance = Add<WarehouseManager>();
        MissionManager.Instance = missions = Add<MissionManager>();
        missions.LoadMissionsFromJson();
        study = missions.GetMissionData(MissionId);
        Assert.NotNull(study, "必须从真实配置加载整理传承任务");
        UIManager manager = Add<UIManager>();
        UIManager.Instance = manager;
        manager.Configure(manager.transform, manager.transform, manager.transform, null, null,
            Array.Empty<UIWindowRegistration>());
        Assert.IsNull(SaveManager.Instance, "界面测试不得写用户存档");
    }

    [TearDown]
    public void TearDown()
    {
        for (int index = created.Count - 1; index >= 0; index--)
            if (created[index] != null) Object.DestroyImmediate(created[index]);
        created.Clear();
        ClearStatics();
        WorldMapSession.Clear();
    }

    [TestCase(1920f, 1080f)]
    [TestCase(1280f, 720f)]
    public void OtherPage_ExposesRealStudyAndOrdinaryDispatchStartsIt(float width, float height)
    {
        MissionPanel view = OpenOther(width, height);
        Button choice = StudyButton(view);
        Assert.That(choice.interactable, Is.True);
        Assert.That(TextOf(view), Does.Contain("传承整理"));
        AssertReachable(view, choice);
        choice.onClick.Invoke();
        Assert.That(TextOf(view), Does.Contain("+10"), "实际选中详情必须预览传承准备收益");
        Assert.That(TextOf(view), Does.Contain("请选择弟子"));
        Rebuild(view, width, height);
        TMP_Text detail = (TMP_Text)typeof(MissionPanel).GetField("statusText", PrivateInstance).GetValue(view);
        Assert.That(detail.gameObject.activeInHierarchy, Is.True);
        Assert.That(detail.GetPreferredValues(detail.text, detail.rectTransform.rect.width, Mathf.Infinity).y,
            Is.LessThanOrEqualTo(detail.rectTransform.rect.height + 1f), "收益和拒绝原因换行后仍完整可见");
        Bounds detailBounds = BoundsIn(view.GetComponent<RectTransform>(), detail.rectTransform);
        Assert.That(detailBounds.min.y, Is.GreaterThanOrEqualTo(-height / 2f - 0.5f));
        Assert.That(detailBounds.max.y, Is.LessThanOrEqualTo(height / 2f + 0.5f));
        view.OnStartButtonClick();
        Assert.That(missions.GetActiveMissions(), Is.Empty, "未选弟子不能直接提交");

        NPCRuntime actor = npcs.GetRuntime("study_actor");
        view.SetSelectedNPC(actor);
        view.OnStartButtonClick();
        Mission running = missions.GetActiveMissions().Single();
        Assert.That(running.Data.id, Is.EqualTo(MissionId));
        Assert.That(running.AssignedNPC.CharacterId, Is.EqualTo(actor.CharacterId));
        Assert.That(running.RemainingDays, Is.EqualTo(3));
        Assert.That(running.State, Is.EqualTo(MissionState.Active));
        Assert.That(player.playerData.founding.inheritancePreparationProgress, Is.Zero,
            "普通提交只登记任务，不提前给予准备度");
    }

    [TestCase(1920f, 1080f)]
    [TestCase(1280f, 720f)]
    public void RunningStudy_DisablesSameTargetAndRejectsSelectedSecondDisciple(float width, float height)
    {
        NPCRuntime first = npcs.GetRuntime("study_actor");
        NPCRuntime second = npcs.GetRuntime("other_actor");
        Assert.IsTrue(missions.TryTriggerMission(MissionId, first, out string reason), reason);
        Mission running = first.CurrentMission;
        Assert.IsFalse(missions.CanTriggerMission(MissionId, second, out reason));
        MissionPanel view = OpenOther(width, height);
        Button choice = StudyButton(view);
        Assert.That(choice.interactable, Is.False);
        Assert.That(Label(choice), Does.Contain(reason));
        AssertReachable(view, choice);
        // 模拟旧选择在另一名弟子接单后仍尝试确认；提交也必须重校验。
        choice.onClick.Invoke();
        view.SetSelectedNPC(second);
        view.OnStartButtonClick();
        Assert.That(TextOf(view), Does.Contain(reason));
        CollectionAssert.AreEqual(new[] { running }, missions.GetActiveMissions());
        Assert.That(first.CurrentMission, Is.SameAs(running));
        Assert.That(second.CurrentMission, Is.Null);
        Assert.That(player.playerData.founding.inheritancePreparationProgress, Is.Zero);
    }

    [TestCase(1920f, 1080f)]
    [TestCase(1280f, 720f)]
    public void PreparationAtOneHundred_HidesEntryAndRejectsAStaleSelection(float width, float height)
    {
        MissionPanel view = OpenOther(width, height);
        StudyButton(view).onClick.Invoke();
        view.SetSelectedNPC(npcs.GetRuntime("study_actor"));
        player.playerData.founding.inheritancePreparationProgress = 100;
        Assert.IsFalse(missions.CanTriggerMission(MissionId, npcs.GetRuntime("study_actor"), out string reason));
        view.OnStartButtonClick();
        Assert.That(TextOf(view), Does.Contain(reason));
        Assert.That(missions.GetActiveMissions(), Is.Empty);
        view.OpenSectRepairs();
        OtherTab(view).onClick.Invoke();
        Rebuild(view, width, height);
        Assert.That(view.GetComponentsInChildren<Button>().Any(button => Label(button).StartsWith(study.name, StringComparison.Ordinal)), Is.False);
    }

    private MissionPanel OpenOther(float width, float height)
    {
        GameObject root = new GameObject("InheritanceStudyMissionPanel", typeof(RectTransform));
        created.Add(root);
        root.SetActive(false);
        MissionPanel view = root.AddComponent<MissionPanel>();
        RuntimeUIFactory.Canvas(root, 840);
        typeof(MissionPanel).GetField("missionPanel", PrivateInstance).SetValue(view, root);
        view.npcNameText = RuntimeUIFactory.Text(root.transform, string.Empty);
        // 与已有 ActionEntry 夹具一致，EditMode 显式执行生产打开流程初始化。
        typeof(MissionPanel).GetMethod("OnEnable", PrivateInstance).Invoke(view, null);
        view.OpenSectRepairs();
        OtherTab(view).onClick.Invoke();
        Rebuild(view, width, height);
        return view;
    }

    private static void Rebuild(MissionPanel view, float width, float height)
    {
        view.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
        RectTransform root = view.GetComponent<RectTransform>();
        root.sizeDelta = new Vector2(width, height);
        for (int pass = 0; pass < 2; pass++)
        {
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(root);
            foreach (ScrollRect scroll in view.GetComponentsInChildren<ScrollRect>())
                LayoutRebuilder.ForceRebuildLayoutImmediate(scroll.content);
        }
        Canvas.ForceUpdateCanvases();
    }

    private static void AssertReachable(MissionPanel view, Button button)
    {
        ScrollRect scroll = button.GetComponentInParent<ScrollRect>();
        Assert.NotNull(scroll);
        Assert.That(scroll.viewport.rect.width, Is.GreaterThan(200f));
        Assert.That(scroll.viewport.rect.height, Is.GreaterThan(150f));
        RectTransform rect = button.GetComponent<RectTransform>();
        Assert.That(button.gameObject.activeInHierarchy, Is.True);
        Assert.That(rect.rect.height, Is.GreaterThanOrEqualTo(47.5f));
        Assert.That(rect.rect.width, Is.GreaterThan(200f));
        Bounds target = BoundsIn(scroll.content, rect);
        float excess = scroll.content.rect.height - scroll.viewport.rect.height;
        if (excess > 0f)
            scroll.verticalNormalizedPosition = 1f - Mathf.Clamp01((scroll.content.rect.yMax - target.max.y) / excess);
        Canvas.ForceUpdateCanvases();
        Bounds visible = BoundsIn(scroll.viewport, rect);
        Assert.That(visible.min.x, Is.GreaterThanOrEqualTo(scroll.viewport.rect.xMin - 0.5f));
        Assert.That(visible.max.x, Is.LessThanOrEqualTo(scroll.viewport.rect.xMax + 0.5f));
        Assert.That(visible.min.y, Is.GreaterThanOrEqualTo(scroll.viewport.rect.yMin - 0.5f));
        Assert.That(visible.max.y, Is.LessThanOrEqualTo(scroll.viewport.rect.yMax + 0.5f));
        TMP_Text text = button.GetComponentInChildren<TMP_Text>();
        Assert.That(text.GetPreferredValues(text.text, text.rectTransform.rect.width, Mathf.Infinity).y,
            Is.LessThanOrEqualTo(text.rectTransform.rect.height + 1f));
    }

    private static Bounds BoundsIn(RectTransform parent, RectTransform target)
    {
        Vector3[] corners = new Vector3[4];
        target.GetWorldCorners(corners);
        Bounds result = new Bounds(parent.InverseTransformPoint(corners[0]), Vector3.zero);
        foreach (Vector3 corner in corners) result.Encapsulate(parent.InverseTransformPoint(corner));
        return result;
    }

    private Button StudyButton(MissionPanel view) => view.GetComponentsInChildren<Button>()
        .Single(button => Label(button).StartsWith(study.name, StringComparison.Ordinal));
    private static Button OtherTab(MissionPanel view) => view.GetComponentsInChildren<Button>().Single(button => Label(button) == "其他任务");
    private static string Label(Button button) => button.GetComponentInChildren<TMP_Text>().text;
    private static string TextOf(Component view) => string.Join("\n", view.GetComponentsInChildren<TMP_Text>().Select(text => text.text));
    private T Add<T>() where T : Component { GameObject root = new GameObject(typeof(T).Name, typeof(RectTransform)); created.Add(root); return root.AddComponent<T>(); }
    private static CharacterState Character(string id) => new CharacterState
    {
        characterId = id, displayName = id, hasGeneratedProfile = true, realm = CultivationRealm.QiRefining,
        baseAttack = 10, baseIntelligence = 10, baseAgility = 10, basePhysique = 10,
        baseComprehension = 10, baseCombatComprehension = 10
    };

    private static void ClearStatics()
    {
        UIManager.Instance = null;
        PlayerManager.Instance = null;
        NPCManager.Instance = null;
        MissionManager.Instance = null;
        WarehouseManager.Instance = null;
        RewardManager.Instance = null;
        TimeManager.Instance = null;
        ItemDatabase.Instance = null;
        typeof(EventManager).GetProperty("Instance").SetValue(null, null);
        typeof(SaveManager).GetProperty("Instance").SetValue(null, null);
        ExternalThreatRules.ResetForTests();
    }
}
