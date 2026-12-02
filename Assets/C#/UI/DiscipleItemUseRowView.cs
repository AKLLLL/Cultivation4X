using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>弟子概览中的物品使用行，只显示领域查询结果并转发点击。</summary>
public sealed class DiscipleItemUseRowView : MonoBehaviour
{
    [SerializeField] private TMP_Text nameText;
    [SerializeField] private TMP_Text previewText;
    [SerializeField] private TMP_Text reasonText;
    [SerializeField] private Button useButton;

    public void Configure(TMP_Text name, TMP_Text preview, TMP_Text reason, Button button)
    {
        nameText = name;
        previewText = preview;
        reasonText = reason;
        useButton = button;
    }

    public void Bind(DiscipleItemUseSnapshot item, Action onUse)
    {
        nameText.text = $"{item.name} ×{item.count}";
        previewText.text = item.preview ?? string.Empty;
        previewText.gameObject.SetActive(!string.IsNullOrWhiteSpace(item.preview));
        reasonText.text = item.reason ?? string.Empty;
        reasonText.gameObject.SetActive(!string.IsNullOrWhiteSpace(item.reason));
        useButton.interactable = item.canUse;
        useButton.onClick.RemoveAllListeners();
        useButton.onClick.AddListener(() => onUse?.Invoke());
    }

    internal void BindScheduledDose(DiscipleItemUseSnapshot item, int selectedDay, Action<int> selectDay,
        Action<int> schedule, Action cancel)
    {
        int index = Mathf.Max(0, item.trainingDates.IndexOf(selectedDay));
        bool booked = item.bookedTrainingDay > 0;
        Bind(item, () =>
        {
            if (booked) cancel();
            else if (item.trainingDates.Count > 0) schedule(item.trainingDates[index]);
        });
        TMP_Text label = useButton.GetComponentInChildren<TMP_Text>();
        if (booked || !item.canUse)
        {
            label.text = booked ? "取消用药" : "安排用药";
            return;
        }
        Button earlier = null;
        Button later = null;
        void ShowDate()
        {
            GameDateTime date = GameCalendarRules.FromActiveDay(item.trainingDates[index], 0f);
            selectDay(date.absoluteDay);
            label.text = $"{date.month}月{date.day}日用药";
            if (earlier != null) earlier.interactable = index > 0;
            if (later != null) later.interactable = index + 1 < item.trainingDates.Count;
        }
        if (item.trainingDates.Count > 1)
        {
            GameObject controls = new GameObject("TrainingDate", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            controls.transform.SetParent(transform, false);
            HorizontalLayoutGroup layout = controls.GetComponent<HorizontalLayoutGroup>();
            layout.spacing = 6f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
            useButton.transform.SetParent(controls.transform, false);
            earlier = DateArrow(layout, "上一日", () => { index--; ShowDate(); });
            earlier.transform.SetAsFirstSibling();
            later = DateArrow(layout, "下一日", () => { index++; ShowDate(); });
            useButton.GetComponent<LayoutElement>().flexibleWidth = 1f;
        }
        ShowDate();
    }

    private Button DateArrow(HorizontalLayoutGroup parent, string text, Action step)
    {
        Button arrow = Instantiate(useButton, parent.transform, false);
        arrow.name = text;
        arrow.GetComponentInChildren<TMP_Text>().text = text;
        LayoutElement size = arrow.GetComponent<LayoutElement>();
        size.minWidth = size.preferredWidth = 74f;
        size.flexibleWidth = 0f;
        arrow.onClick.RemoveAllListeners();
        arrow.onClick.AddListener(() => step());
        return arrow;
    }
}
