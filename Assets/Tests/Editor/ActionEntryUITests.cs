using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Cultivation4X.WorldMap;
using Newtonsoft.Json;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

public sealed class ActionEntryUITests
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly List<Object> created = new List<Object>();
    private MissionManager missions;
    private WarehouseManager warehouse;
    private NPCManager npcs;
    private MissionData recipe;
    private NPCRuntime actor;

    [SetUp]
    public void SetUp()
    {
        ClearStatics();
        WorldMapSession.Clear();
        PlayerManager player = Add<PlayerManager>("Player");
        PlayerManager.Instance = player;
        player.playerData = new PlayerData
        {
            availableFacilities = new List<FacilityType> { FacilityType.AlchemyRoom },
            founding = new FoundingState
            {
                initialized = true, sectCreated = true, stage = FoundingStage.Cave,
                selectedTechniqueId = "chiyang", village = new VillageState()
            }
        };
        NPCManager.Instance = npcs = Add<NPCManager>("Npcs");
        npcs.RestoreCharacters(new[] { Character("ui_actor", "待命弟子"), Character("ui_worker", "炼丹弟子") });
        foreach (NPCRuntime npc in npcs.GetAllNPC()) created.Add(npc.Data);
        actor = npcs.GetRuntime("ui_actor");
        WarehouseManager.Instance = warehouse = Add<WarehouseManager>("Warehouse");
        MissionManager.Instance = missions = Add<MissionManager>("Missions");
        missions.LoadMissionsFromJson();
        recipe = missions.GetMissionData("production_001");
        Assert.NotNull(recipe);
        warehouse.warehouseData.items = recipe.itemCosts.GroupBy(cost => cost.itemId)
            .Select(group => new ItemStack { itemId = group.Key, count = group.Sum(cost => cost.count) + 5 }).ToList();
        UIManager manager = Add<UIManager>("UiManager");
        UIManager.Instance = manager;
        manager.Configure(manager.transform, manager.transform, manager.transform, null, null,
            Array.Empty<UIWindowRegistration>());
        Assert.IsNull(SaveManager.Instance, "界面回归不得写入用户磁盘存档");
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

    [Test]
    public void BothRecipeListsAllowSelectionButUnselectedActorCannotStartMission()
    {
        ActionAvailability availability = ActionAvailabilityRules.QueryMission(recipe, null, ActionDecisionContext.ForPlayer());
        Assert.IsTrue(availability.CanSelect);
        Assert.IsFalse(availability.CanExecute);
        MissionPanel missionView = OpenMissionView();
        AlchemyPanel alchemyView = OpenAlchemyView();
        Button missionChoice = RecipeButton(missionView);
        Button alchemyChoice = alchemyView.GetComponentsInChildren<Button>()
            .Single(button => Label(button).Contains("派遣弟子：" + recipe.name));
        Assert.IsTrue(missionChoice.interactable);
        Assert.IsTrue(alchemyChoice.interactable);

        string stock = JsonConvert.SerializeObject(warehouse.warehouseData);
        missionChoice.onClick.Invoke();
        Assert.That(TextOf(missionView), Does.Contain("请选择弟子"));
        missionView.OnStartButtonClick();

        Assert.IsEmpty(missions.GetActiveMissions());
        Assert.IsNull(actor.CurrentMission);
        Assert.AreEqual(stock, JsonConvert.SerializeObject(warehouse.warehouseData));
        Assert.IsTrue(missionView.gameObject.activeSelf);
    }

    [Test]
    public void MissingCostsDisableBothListsAndSelectedActorGetsTheSameRefusal()
    {
        ItemReward cost = recipe.itemCosts.First(item => item.count > 0);
        warehouse.warehouseData.items.Single(item => item.itemId == cost.itemId).count =
            recipe.itemCosts.Where(item => item.itemId == cost.itemId).Sum(item => item.count) - 1;
        Assert.IsFalse(missions.CanTriggerMission(recipe.id, actor, out string reason));
        Assert.That(ActionAvailabilityRules.QueryMission(recipe, actor, ActionDecisionContext.ForPlayer()).ReasonCode,
            Is.EqualTo(ActionBlockReason.InsufficientItems));
        Assert.That(reason, Does.Contain("不足"));
        MissionPanel missionView = OpenMissionView();
        AlchemyPanel alchemyView = OpenAlchemyView();
        Assert.IsFalse(RecipeButton(missionView).interactable);
        Assert.That(Label(RecipeButton(missionView)), Does.Contain(reason));
        Button alchemyChoice = alchemyView.GetComponentsInChildren<Button>()
            .Single(button => button.name == "Recipe_" + recipe.id);
        Assert.AreEqual(reason, Label(alchemyChoice));
        Assert.IsFalse(alchemyChoice.interactable);
        missionView.SelectMission(recipe.id);
        missionView.SetSelectedNPC(actor);
        Assert.That(TextOf(missionView), Does.Contain(reason));

        string stock = JsonConvert.SerializeObject(warehouse.warehouseData);
        missionView.OnStartButtonClick();

        Assert.IsEmpty(missions.GetActiveMissions());
        Assert.IsNull(actor.CurrentMission);
        Assert.AreEqual(stock, JsonConvert.SerializeObject(warehouse.warehouseData));
        Assert.That(TextOf(missionView), Does.Contain(reason));
    }

    [Test]
    public void OccupiedFacilityBlocksMissionConfirmationAndAlchemyShowsItsActualWorker()
    {
        NPCRuntime worker = npcs.GetRuntime("ui_worker");
        Assert.IsTrue(missions.TryTriggerMission(recipe.id, worker, out string reason), reason);
        Mission running = worker.CurrentMission;
        Assert.NotNull(running);
        Assert.IsFalse(missions.CanTriggerMission(recipe.id, actor, out reason));
        Assert.That(reason, Does.Contain("设施正在使用"));
        MissionPanel missionView = OpenMissionView();
        AlchemyPanel alchemyView = OpenAlchemyView();
        Assert.IsFalse(RecipeButton(missionView).interactable);
        Assert.That(Label(RecipeButton(missionView)), Does.Contain(reason));
        Assert.That(TextOf(alchemyView), Does.Contain("当前炼丹：" + recipe.name)
            .And.Contain(worker.Character.displayName).And.Contain("剩余 " + running.RemainingDays + " 天"));
        Assert.IsFalse(alchemyView.GetComponentsInChildren<Button>()
            .Any(button => Label(button).Contains("派遣弟子：")));
        missionView.SelectMission(recipe.id);
        missionView.SetSelectedNPC(actor);
        string stock = JsonConvert.SerializeObject(warehouse.warehouseData);
        missionView.OnStartButtonClick();

        CollectionAssert.AreEqual(new[] { running }, missions.GetActiveMissions());
        Assert.AreSame(running, worker.CurrentMission);
        Assert.IsNull(actor.CurrentMission);
        Assert.AreEqual(stock, JsonConvert.SerializeObject(warehouse.warehouseData));
        Assert.That(TextOf(missionView), Does.Contain(reason));
    }

    private MissionPanel OpenMissionView()
    {
        GameObject root = new GameObject("ActionEntryUI_MissionPanel", typeof(RectTransform));
        created.Add(root);
        root.SetActive(false);
        MissionPanel view = root.AddComponent<MissionPanel>();
        RuntimeUIFactory.Canvas(view.gameObject, 840);
        typeof(MissionPanel).GetField("missionPanel", PrivateInstance).SetValue(view, view.gameObject);
        view.npcNameText = RuntimeUIFactory.Text(view.transform, string.Empty);
        // EditMode 不执行普通 MonoBehaviour 的 OnEnable；先补齐生产打开流程的初始化。
        typeof(MissionPanel).GetMethod("OnEnable", PrivateInstance).Invoke(view, null);
        Assert.IsTrue(view.OpenLocationMissions(new WorldLocation
        {
            id = "ui_recipe_location", name = "炼丹任务入口",
            availableMissionIds = new List<string> { recipe.id }
        }));
        Rebuild(view);
        return view;
    }

    private AlchemyPanel OpenAlchemyView()
    {
        AlchemyPanel view = Add<AlchemyPanel>("AlchemyPanel");
        if (typeof(AlchemyPanel).GetField("panel", PrivateInstance).GetValue(view) == null)
            typeof(AlchemyPanel).GetMethod("Awake", PrivateInstance).Invoke(view, null);
        view.OpenFromSectLayout();
        Rebuild(view);
        return view;
    }

    private static void Rebuild(Component view)
    {
        Canvas canvas = view.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        RectTransform root = view.GetComponent<RectTransform>();
        root.sizeDelta = new Vector2(1280f, 720f);
        Canvas.ForceUpdateCanvases();
        LayoutRebuilder.ForceRebuildLayoutImmediate(root);
        Canvas.ForceUpdateCanvases();
    }

    private Button RecipeButton(MissionPanel view) => view.GetComponentsInChildren<Button>()
        .Single(button => Label(button).StartsWith(recipe.name, StringComparison.Ordinal));

    private static string Label(Button button) => button.GetComponentInChildren<TMP_Text>().text;
    private static string TextOf(Component view) => string.Join("\n",
        view.GetComponentsInChildren<TMP_Text>().Select(text => text.text));

    private T Add<T>(string name) where T : Component
    {
        GameObject root = new GameObject("ActionEntryUI_" + name, typeof(RectTransform));
        created.Add(root);
        return root.AddComponent<T>();
    }

    private static CharacterState Character(string id, string name) => new CharacterState
    {
        characterId = id, displayName = name, hasGeneratedProfile = true,
        realm = CultivationRealm.QiRefining, baseAttack = 10, baseIntelligence = 10,
        baseAgility = 10, basePhysique = 10, baseComprehension = 10, baseCombatComprehension = 10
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
