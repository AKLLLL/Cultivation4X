using TMPro;
using UnityEngine;
using System.Collections.Generic;
using UnityEngine.UI;
/// <summary>
/// 任务节点选择界面
/// </summary>
public class MissionNodePanel : MonoBehaviour
{

    public TMP_Text titleText;

    public TMP_Text descriptionText;

    [Header("三个选项按钮")]
    public Button option1Button;
    public Button option2Button;
    public Button option3Button;
    [Header("按钮文字")]
    public TMP_Text option1Text;
    public TMP_Text option2Text;
    public TMP_Text option3Text;
    //当前等待选择的任务
    private Mission currentMission;

   // private List<MissionOptionButton> buttons =new List<MissionOptionButton>();
    /// <summary>
    /// 打开节点界面
    /// </summary>

    public void Show(
        Mission mission)
    {

        currentMission = mission;


        MissionNodeData node =
            mission.CurrentNode;

        titleText.text =
            $"{mission.Data.name}：{node.title}";

        descriptionText.text =
            $"执行弟子：{mission.AssignedNPC?.Data.npcName ?? "未知"}\n{node.description}";
        if (!string.IsNullOrEmpty(mission.NodeFailureReason))
            descriptionText.text += $"\n<color=#ff9a5c>{mission.NodeFailureReason}</color>";
        //先全部隐藏

        option1Button.gameObject.SetActive(false);

        option2Button.gameObject.SetActive(false);

        option3Button.gameObject.SetActive(false);
        //根据选项数量显示

        if (node.options.Count >= 1)
        {
            option1Button.gameObject.SetActive(true);

            option1Text.text =
                node.options[0].text;

            option1Button.onClick.RemoveAllListeners();

            option1Button.onClick.AddListener(
                () =>
                {
                    SelectOption(0);
                });

        }
        if (node.options.Count >= 2)
        {

            option2Button.gameObject.SetActive(true);

            option2Text.text =
                node.options[1].text;

            option2Button.onClick.RemoveAllListeners();

            option2Button.onClick.AddListener(
                () =>
                {
                    SelectOption(1);
                });
        }
        if (node.options.Count >= 3)
        {
            option3Button.gameObject.SetActive(true);

            option3Text.text =
                node.options[2].text;

            option3Button.onClick.RemoveAllListeners();

            option3Button.onClick.AddListener(
                () =>
                {
                    SelectOption(2);
                });

        }

        gameObject.SetActive(true);

    }




    /// <summary>
    /// 玩家选择
    /// </summary>
    public void SelectOption(
        int index)
    {

        if (currentMission == null)
            return;



        Mission selected = currentMission;
        selected.SelectOption(index);
        if (selected.State == MissionState.WaitingNode && selected.CurrentNode != null)
        {
            // 失败预检或同日连续节点仍需要选择，不覆盖刚刚重新打开的面板。
            Show(selected);
            return;
        }
        if (MissionManager.Instance?.TryOpenNextPendingNode() == true) return;
        currentMission = null;
        gameObject.SetActive(false);

    }

}
