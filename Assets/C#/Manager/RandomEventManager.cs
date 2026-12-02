using UnityEngine;
using System.Collections.Generic;
using Newtonsoft.Json;

/// <summary>
/// 随机任务生成器
/// 负责从任务池中生成随机任务
/// </summary>
public class RandomEventManager : MonoBehaviour
{

    public static RandomEventManager Instance;

    //事件模板
    private Dictionary<string, MissionData> eventTemplates
        =
        new Dictionary<string, MissionData>();
    /// <summary>
    /// 所有任务配置
    /// 来自Json读取后的任务池
    /// </summary>
    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;

            DontDestroyUtility.MarkPersistent(gameObject);
        }
        else
        {
            Destroy(gameObject);
        }
    }
    private void Start()
    {
        LoadEvents();
    }
    /// <summary>
    /// 加载事件JSON
    /// </summary>
    private void LoadEvents()
    {
        eventTemplates.Clear();

        TextAsset[] files =
        Resources.LoadAll<TextAsset>(
            "Configs/Events"
        );

        foreach (TextAsset file in files)
        {

            MissionData data =
            JsonConvert.DeserializeObject<MissionData>(
                file.text
            );

            if (data == null)
                continue;

            eventTemplates.Add(
                data.id,
                data
            );

            Debug.Log(
            $"加载随机事件:{data.name}"
            );

        }

        Debug.Log(
        $"随机事件数量:{eventTemplates.Count}"
        );
    }
    public void TriggerRandomEvent(
       NPCRuntime npc
   )
    {

        if (eventTemplates.Count == 0)
            return;

        List<MissionData> list =
            new List<MissionData>(
                eventTemplates.Values
            );

        MissionData data =
            list[
            Random.Range(
                0,
                list.Count
            )
            ];

        CreateEvent(
            data,
            npc
        );

    }
    /// <summary>
    /// 创建事件任务
    /// </summary>
    private void CreateEvent(MissionData data, NPCRuntime npc)
    {
        if (MissionManager.Instance == null) { Debug.LogWarning("任务系统未初始化"); return; }
        if (!MissionManager.Instance.TryStartStoryMission(data, npc, out string reason)) Debug.LogWarning(reason);
    }

    public bool CanTriggerEvent(string id, NPCRuntime npc, out string reason)
    {
        if (string.IsNullOrWhiteSpace(id) || !eventTemplates.TryGetValue(id, out MissionData data))
        { reason = "事件任务模板不存在"; return false; }
        ActionAvailability availability = ActionAvailabilityRules.QueryMission(data, npc, ActionDecisionContext.ForStory());
        reason = availability.Reason;
        return availability.CanExecute;
    }

    public bool TryTriggerEvent(string id, NPCRuntime npc, out string reason)
    {
        if (!CanTriggerEvent(id, npc, out reason)) return false;
        return MissionManager.Instance.TryStartStoryMission(eventTemplates[id], npc, out reason);
    }

    public void TriggerEvent(string id, NPCRuntime npc)
    {
        if (!TryTriggerEvent(id, npc, out string reason)) Debug.LogWarning(reason);
    }
    public void TestRandomEvent()
    {
        NPCRuntime npc =
            NPCManager.Instance.GetAllNPC()[0];


        RandomEventManager.Instance
        .TriggerRandomEvent(npc);
    }
}
