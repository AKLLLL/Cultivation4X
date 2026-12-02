#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public static class GlobalUIAssetBuilder
{
    private const string FontPath = "Assets/Resources/SourceHanSansHWSC-Bold SDF.asset";
    private const string ThemePath = "Assets/UI/Theme/CultivationUITheme.asset";
    private const string CommonPath = "Assets/UI/Prefabs/Common";
    private const string DisciplePath = "Assets/UI/Prefabs/Disciple";
    private const string MonthlyPlanPath = "Assets/UI/Prefabs/MonthlyPlan";
    private const string MonthlyReportPath = "Assets/UI/Prefabs/MonthlyReport";
    private const string SectOrganizationBodyPath = "Assets/Resources/Prefab/UI/SectOrganizationBody.prefab";
    private const string RootPath = "Assets/Resources/Prefab/UI/UIRoot.prefab";
    private const string ScenePath = "Assets/Scenes/SampleScene.unity";
    // 三行 30 + 24 + 24，加上下边距 14 和间距 6，共需 98；留 2 像素余量。
    private const float DiscipleListItemHeight = 100f;
    private const string ItemUseRowPath = DisciplePath + "/DiscipleItemUseRow.prefab";

    [MenuItem("Cultivation4X/UI/Migrate Disciple Item Use")]
    public static void MigrateDiscipleItemUse()
    {
        const string path = DisciplePath + "/DiscipleCenter.prefab";
        byte[] previousBytes = System.IO.File.ReadAllBytes(path);
        string previousText = System.Text.Encoding.UTF8.GetString(previousBytes);
        string previousGuid = AssetDatabase.AssetPathToGUID(path);
        HashSet<string> previousIds = PrefabObjectIds(previousText);
        TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
        if (font == null) throw new System.InvalidOperationException($"缺少 TMP 字体: {FontPath}");
        DiscipleItemUseRowView row = EnsureDiscipleItemUseRow(font);
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            DiscipleCenterView view = root.GetComponent<DiscipleCenterView>();
            SerializedObject serialized = new SerializedObject(view);
            TMP_Text aura = serialized.FindProperty("dailyAuraText").objectReferenceValue as TMP_Text;
            if (aura == null) throw new System.InvalidOperationException("弟子概览缺少既有灵气文本引用");
            AttachItemUseSection(view, aura.transform.parent, font, row);
            PrefabUtility.SaveAsPrefabAsset(root, path, out bool saved);
            if (!saved) throw new System.InvalidOperationException("弟子物品使用区保存失败");
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
        HashSet<string> afterIds = PrefabObjectIds(System.IO.File.ReadAllText(path));
        if (!previousIds.IsSubsetOf(afterIds) || AssetDatabase.AssetPathToGUID(path) != previousGuid)
        {
            System.IO.File.WriteAllBytes(path, previousBytes);
            AssetDatabase.ImportAsset(path);
            throw new System.InvalidOperationException("定向更新改变了旧 Prefab 对象 ID，已恢复原弟子中心");
        }
        AssetDatabase.SaveAssets();
        NormalizeDiscipleItemUsePrefabs();
        Debug.Log($"弟子物品使用区定向更新完成，保留 {previousIds.Count} 个旧对象 fileID 与 Prefab GUID。");
    }

    private static void NormalizeDiscipleItemUsePrefabs()
    {
        foreach (string path in new[] { DisciplePath + "/DiscipleCenter.prefab", ItemUseRowPath })
        {
            string yaml = System.IO.File.ReadAllText(path);
            string normalized = System.Text.RegularExpressions.Regex.Replace(yaml, @"(?m)[ \t]+(?=\r?$)", string.Empty);
            if (normalized == yaml) continue;
            System.IO.File.WriteAllText(path, normalized, new System.Text.UTF8Encoding(false));
            AssetDatabase.ImportAsset(path);
        }
    }

    private static HashSet<string> PrefabObjectIds(string yaml) => new HashSet<string>(
        System.Text.RegularExpressions.Regex.Matches(yaml, @"(?m)^--- !u!\d+ &(-?\d+)")
            .Cast<System.Text.RegularExpressions.Match>().Select(match => match.Groups[1].Value));

    private static DiscipleItemUseRowView EnsureDiscipleItemUseRow(TMP_FontAsset font)
    {
        GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(ItemUseRowPath);
        if (existing != null) return existing.GetComponent<DiscipleItemUseRowView>();
        GameObject root = Panel(null, "DiscipleItemUseRow", UIComponentStyles.InfoCard);
        VerticalLayoutGroup layout = root.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(10, 10, 8, 8);
        layout.spacing = 6f;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        root.AddComponent<LayoutElement>().flexibleHeight = 0f;
        TMP_Text name = CreateItemUseText(root.transform, "物品 ×1", 17f, font);
        name.gameObject.name = "ItemName";
        name.fontStyle = FontStyles.Bold;
        TMP_Text preview = CreateItemUseText(root.transform, "实际效果预览", 15f, font);
        preview.gameObject.name = "Preview";
        TMP_Text reason = CreateItemUseText(root.transform, "当前无法使用", 15f, font);
        reason.gameObject.name = "Reason";
        reason.color = new Color(0.94f, 0.72f, 0.48f, 1f);
        Button use = CreateButton(root.transform, "使用", font);
        use.name = "UseButton";
        LayoutElement buttonSize = use.GetComponent<LayoutElement>();
        buttonSize.minHeight = buttonSize.preferredHeight = 40f;
        buttonSize.flexibleHeight = 0f;
        DiscipleItemUseRowView row = root.AddComponent<DiscipleItemUseRowView>();
        row.Configure(name, preview, reason, use);
        PrefabUtility.SaveAsPrefabAsset(root, ItemUseRowPath, out bool saved);
        Object.DestroyImmediate(root);
        if (!saved) throw new System.InvalidOperationException("物品使用行 Prefab 保存失败");
        return AssetDatabase.LoadAssetAtPath<GameObject>(ItemUseRowPath).GetComponent<DiscipleItemUseRowView>();
    }

    private static TMP_Text CreateItemUseText(Transform parent, string text, float size, TMP_FontAsset font)
    {
        TMP_Text label = CreateText(parent, text, size, font, -1f);
        label.enableWordWrapping = true;
        label.alignment = TextAlignmentOptions.TopLeft;
        label.overflowMode = TextOverflowModes.Overflow;
        LayoutElement layout = label.GetComponent<LayoutElement>();
        layout.minHeight = 22f;
        layout.flexibleHeight = 0f;
        return label;
    }

    private static void AttachItemUseSection(DiscipleCenterView view, Transform overviewContent,
        TMP_FontAsset font, DiscipleItemUseRowView row)
    {
        Transform existing = overviewContent.Find("ItemUseSection");
        if (existing != null)
        {
            view.ConfigureItemUse(existing.Find("ItemUseRows").GetComponent<RectTransform>(), row,
                existing.Find("Empty").GetComponent<TMP_Text>(), existing.Find("Feedback").GetComponent<TMP_Text>());
            return;
        }
        GameObject section = new GameObject("ItemUseSection", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
        section.transform.SetParent(overviewContent, false);
        VerticalLayoutGroup layout = section.GetComponent<VerticalLayoutGroup>();
        layout.spacing = 8f;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        section.GetComponent<LayoutElement>().flexibleHeight = 0f;
        TMP_Text title = CreateItemUseText(section.transform, "使用物品", 18f, font);
        title.name = "Title";
        title.fontStyle = FontStyles.Bold;
        TMP_Text empty = CreateItemUseText(section.transform, "仓库中暂无可使用物品。", 15f, font);
        empty.name = "Empty";
        TMP_Text feedback = CreateItemUseText(section.transform, string.Empty, 15f, font);
        feedback.name = "Feedback";
        feedback.gameObject.SetActive(false);
        GameObject rows = new GameObject("ItemUseRows", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
        rows.transform.SetParent(section.transform, false);
        VerticalLayoutGroup rowsLayout = rows.GetComponent<VerticalLayoutGroup>();
        rowsLayout.spacing = 8f;
        rowsLayout.childControlWidth = rowsLayout.childControlHeight = true;
        rowsLayout.childForceExpandWidth = true;
        rowsLayout.childForceExpandHeight = false;
        rows.GetComponent<LayoutElement>().flexibleHeight = 0f;
        view.ConfigureItemUse(rows.GetComponent<RectTransform>(), row, empty, feedback);
    }

    [MenuItem("Cultivation4X/UI/Build Global UI V1")]
    public static void Build()
    {
        EnsureFolders();
        TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
        if (font == null) throw new System.InvalidOperationException($"缺少 TMP 字体: {FontPath}");
        UITheme theme = BuildTheme(font);
        BuildCommonPrefabs(font, theme);
        DiscipleListItemView listItem = BuildDiscipleListItem(font);
        DiscipleHistoryItemView historyItem = BuildDiscipleHistoryItem(font);
        GameObject discipleCenter = BuildDiscipleCenter(font, listItem, historyItem);
        GameObject monthlyPlan = BuildMonthlyPlan(font);
        GameObject monthlyReport = BuildMonthlyReport(font);
        BuildSectOrganizationBody();
        BuildUiRoot(font, theme, discipleCenter, monthlyPlan, monthlyReport);
        MigrateSampleScene();
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("Global UI V1 资产与 SampleScene 迁移完成。");
    }

    [MenuItem("Cultivation4X/UI/Migrate Growth Feedback V23")]
    public static void MigrateGrowthFeedbackV23()
    {
        EnsureFolders();
        TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
        UITheme theme = AssetDatabase.LoadAssetAtPath<UITheme>(ThemePath);
        if (font == null || theme == null) throw new System.InvalidOperationException("缺少全局UI字体或主题");
        DiscipleListItemView listItem = BuildDiscipleListItem(font);
        DiscipleHistoryItemView historyItem = BuildDiscipleHistoryItem(font);
        GameObject discipleCenter = BuildDiscipleCenter(font, listItem, historyItem);
        GameObject monthlyPlan = AssetDatabase.LoadAssetAtPath<GameObject>($"{MonthlyPlanPath}/MonthlyPlan.prefab");
        if (monthlyPlan == null) throw new System.InvalidOperationException("缺少月计划 Prefab");
        GameObject monthlyReport = BuildMonthlyReport(font);
        BuildUiRoot(font, theme, discipleCenter, monthlyPlan, monthlyReport);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("V23 弟子成长反馈 UI 迁移完成。");
    }

    [MenuItem("Cultivation4X/UI/Migrate Sect Organization V24")]
    public static void MigrateSectOrganizationV24()
    {
        EnsureFolders();
        BuildSectOrganizationBody();
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("V24 宗门功能区与部门滚动主体 Prefab 迁移完成。");
    }

    [MenuItem("Cultivation4X/UI/Migrate First Development V30")]
    public static void MigrateFirstDevelopmentV30()
    {
        TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
        if (font == null) throw new System.InvalidOperationException($"缺少 TMP 字体: {FontPath}");
        GameObject monthly = PrefabUtility.LoadPrefabContents($"{MonthlyPlanPath}/MonthlyPlan.prefab");
        try
        {
            MonthlyPlanPanel view = monthly.GetComponent<MonthlyPlanPanel>();
            SerializedObject serialized = new SerializedObject(view);
            SerializedProperty preset = serialized.FindProperty("balancedPresetButton");
            if (preset.objectReferenceValue == null)
            {
                Transform library = monthly.transform.Find("MainWorkspace/TemplateLibrary");
                if (library == null) throw new System.InvalidOperationException("月计划缺少模板列表");
                Button button = CreateButton(library, "＋ 均衡安排", font);
                button.transform.SetSiblingIndex(2);
                TMP_Text help = CreateText(library, "21日修炼 / 4日宗务 / 5日自由\n创建新模板后，选择要绑定的弟子。", 13f, font, 46f);
                help.transform.SetSiblingIndex(3);
                help.color = new Color(0.68f, 0.71f, 0.63f, 1f);
                preset.objectReferenceValue = button;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
            PrefabUtility.SaveAsPrefabAsset(monthly, $"{MonthlyPlanPath}/MonthlyPlan.prefab");
        }
        finally { PrefabUtility.UnloadPrefabContents(monthly); }
        GameObject root = PrefabUtility.LoadPrefabContents(RootPath);
        try
        {
            GlobalHudView hud = root.GetComponentInChildren<GlobalHudView>(true);
            SerializedObject serialized = new SerializedObject(hud);
            TMP_Text day = serialized.FindProperty("dayText").objectReferenceValue as TMP_Text;
            if (day == null) throw new System.InvalidOperationException("UIRoot 缺少日期文本引用");
            day.text = "第1年·第1月·第1日　今日0%";
            PrefabUtility.SaveAsPrefabAsset(root, RootPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
        AssetDatabase.SaveAssets();
        Debug.Log("V30 月计划均衡安排与日进度占位已更新；保留既有 Prefab GUID。");
    }

    [MenuItem("Cultivation4X/UI/Repair Disciple List Item Layout")]
    public static void RepairDiscipleListItemLayout()
    {
        string path = $"{DisciplePath}/DiscipleListItem.prefab";
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            LayoutElement size = root.GetComponent<LayoutElement>();
            if (size == null || root.GetComponent<DiscipleListItemView>() == null)
                throw new System.InvalidOperationException("弟子卡片缺少布局或视图组件");
            size.minHeight = DiscipleListItemHeight;
            size.preferredHeight = DiscipleListItemHeight;
            PrefabUtility.SaveAsPrefabAsset(root, path, out bool saved);
            if (!saved) throw new System.InvalidOperationException($"弟子卡片保存失败: {path}");
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
        Debug.Log("弟子卡片高度已定向修复；保留既有对象、绑定与 Prefab GUID。");
    }

    private static GameObject BuildSectOrganizationBody()
    {
        GameObject root = Panel(null, "SectOrganizationBody", UIComponentStyles.InfoCard);
        LayoutElement size = root.AddComponent<LayoutElement>();
        size.flexibleWidth = 1f;
        size.flexibleHeight = 1f;
        RectTransform content = CreateScrollContent(root.transform, "OrganizationScroll", out GameObject scrollRoot);
        scrollRoot.GetComponent<ScrollRect>().scrollSensitivity = 30f;
        Stretch(scrollRoot.GetComponent<RectTransform>());
        scrollRoot.GetComponent<LayoutElement>().flexibleWidth = 1f;
        SectOrganizationBodyView view = root.AddComponent<SectOrganizationBodyView>();
        view.Configure(content);
        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, SectOrganizationBodyPath);
        Object.DestroyImmediate(root);
        return prefab;
    }

    [MenuItem("Cultivation4X/UI/Migrate World Time HUD V22")]
    public static void MigrateWorldTimeHud()
    {
        TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
        if (font == null) throw new System.InvalidOperationException($"缺少 TMP 字体: {FontPath}");
        GameObject root = PrefabUtility.LoadPrefabContents(RootPath);
        try
        {
            Transform top = root.transform.Find("GlobalHudCanvas/ShellRoot/TopBar");
            GlobalHudView hud = root.GetComponentInChildren<GlobalHudView>(true);
            if (top == null || hud == null) throw new System.InvalidOperationException("UIRoot 缺少世界地图顶部 HUD");
            SetPreferredWidth(top.Find("SectGroup"), 190f);
            SetPreferredWidth(top.Find("ResourceGroup"), 245f);
            Transform progress = top.Find("ProgressGroup");
            SetPreferredWidth(progress, 250f);
            Transform action = top.Find("ActionGroup");
            SetPreferredWidth(action, 310f);

            Button pause = action?.GetComponentInChildren<Button>(true);
            if (pause == null) throw new System.InvalidOperationException("顶部 HUD 缺少旧时间操作按钮");
            pause.name = "暂停";
            SetButtonText(pause, "暂停");
            ConfigureHudButton(pause, 54f);
            Button settlement = EnsureHudButton(action, "结算", font, 62f);
            Button speed1 = EnsureHudButton(action, "×1", font, 48f);
            Button speed2 = EnsureHudButton(action, "×2", font, 48f);
            Button speed4 = EnsureHudButton(action, "×4", font, 48f);

            TMP_Text day = progress?.Find("Text")?.GetComponent<TMP_Text>();
            if (day != null)
            {
                day.text = "第1年·第1月·第1日　今日0%";
                LayoutElement daySize = day.GetComponent<LayoutElement>();
                daySize.preferredWidth = 158f;
                daySize.flexibleWidth = 0f;
            }
            Button eventButton = progress?.GetComponentInChildren<Button>(true);
            if (eventButton != null) ConfigureHudButton(eventButton, 76f);

            hud.ConfigureTimeControls(settlement, speed1, speed2, speed4);
            EditorUtility.SetDirty(hud);
            PrefabUtility.SaveAsPrefabAsset(root, RootPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("V22 世界时间 HUD 迁移完成。");
    }

    private static Button EnsureHudButton(Transform parent, string label, TMP_FontAsset font, float width)
    {
        Transform existing = parent?.Find(label);
        Button button = existing == null ? CreateButton(parent, label, font) : existing.GetComponent<Button>();
        SetButtonText(button, label);
        ConfigureHudButton(button, width);
        return button;
    }

    private static void SetButtonText(Button button, string label)
    {
        TMP_Text text = button?.GetComponentInChildren<TMP_Text>(true);
        if (text != null) text.text = label;
    }

    private static void ConfigureHudButton(Button button, float width)
    {
        if (button == null) return;
        LayoutElement size = button.GetComponent<LayoutElement>() ?? button.gameObject.AddComponent<LayoutElement>();
        size.minWidth = width;
        size.preferredWidth = width;
        size.flexibleWidth = 0f;
    }

    private static void SetPreferredWidth(Transform target, float width)
    {
        if (target == null) return;
        LayoutElement size = target.GetComponent<LayoutElement>() ?? target.gameObject.AddComponent<LayoutElement>();
        size.preferredWidth = width;
    }

    private static void EnsureFolders()
    {
        EnsureFolder("Assets", "UI");
        EnsureFolder("Assets/UI", "Theme");
        EnsureFolder("Assets/UI", "Prefabs");
        EnsureFolder("Assets/UI/Prefabs", "Common");
        EnsureFolder("Assets/UI/Prefabs", "Disciple");
        EnsureFolder("Assets/UI/Prefabs", "MonthlyPlan");
        EnsureFolder("Assets/UI/Prefabs", "MonthlyReport");
        EnsureFolder("Assets/Resources/Prefab", "UI");
    }

    private static void EnsureFolder(string parent, string name)
    {
        string path = $"{parent}/{name}";
        if (!AssetDatabase.IsValidFolder(path)) AssetDatabase.CreateFolder(parent, name);
    }

    private static UITheme BuildTheme(TMP_FontAsset font)
    {
        UITheme theme = AssetDatabase.LoadAssetAtPath<UITheme>(ThemePath);
        if (theme == null)
        {
            theme = ScriptableObject.CreateInstance<UITheme>();
            AssetDatabase.CreateAsset(theme, ThemePath);
        }
        theme.font = font;
        theme.background = new Color(0.022f, 0.047f, 0.038f, 0.985f);
        theme.panel = new Color(0.045f, 0.090f, 0.070f, 0.98f);
        theme.card = new Color(0.075f, 0.125f, 0.095f, 0.97f);
        theme.text = new Color(0.91f, 0.92f, 0.84f, 1f);
        theme.secondaryText = new Color(0.63f, 0.70f, 0.61f, 1f);
        theme.accent = new Color(0.48f, 0.38f, 0.17f, 1f);
        EditorUtility.SetDirty(theme);
        return theme;
    }

    private static void BuildCommonPrefabs(TMP_FontAsset font, UITheme theme)
    {
        SaveCommon("TopBar", root =>
        {
            root.AddComponent<HorizontalLayoutGroup>();
            root.GetComponent<Image>().color = theme.panel;
        });
        SaveCommon("NavigationButton", root => CreateButton(root.transform, "导航", font));
        SaveCommon("ScreenFrame", root => root.GetComponent<Image>().color = theme.background);
        SaveCommon("TitleBar", root => CreateText(root.transform, "页面标题", 28, font));
        SaveCommon("TabBar", root => ConfigureCompactTabBar(root));
        SaveCommon("TabButton", root => ConfigureCompactTabButton(
            CreateButton(root.transform, "页签", font)));
        SaveCommon("InfoCard", root =>
        {
            root.GetComponent<Image>().color = UIComponentStyles.InfoCard;
            VerticalLayoutGroup layout = root.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(10, 10, 8, 8);
            layout.spacing = UIComponentStyles.InfoCardSpacing;
            layout.childForceExpandHeight = false;
        });
        SaveCommon("StatusTag", root => CreateText(root.transform, "状态", 16, font));
        SaveCommon("ProgressBar", root =>
        {
            GameObject fill = Panel(root.transform, "Fill", new Color(0.55f, 0.36f, 0.13f, 1f));
            RectTransform rect = fill.GetComponent<RectTransform>();
            rect.anchorMax = new Vector2(0.6f, 1f);
        });
        SaveCommon("ListItem", root => CreateButton(root.transform, "列表项", font));
        SaveCommon("EmptyState", root => CreateText(root.transform, "暂无内容", 18, font));
        SaveCommon("ReturnToMapButton", root => CreateButton(root.transform, "返回地图", font));
    }

    private static void SaveCommon(string name, System.Action<GameObject> build)
    {
        GameObject root = Panel(null, name, new Color(0.10f, 0.09f, 0.075f, 0.96f));
        build(root);
        PrefabUtility.SaveAsPrefabAsset(root, $"{CommonPath}/{name}.prefab");
        Object.DestroyImmediate(root);
    }

    private static DiscipleListItemView BuildDiscipleListItem(TMP_FontAsset font)
    {
        GameObject root = new GameObject("DiscipleListItem", typeof(RectTransform), typeof(Image),
            typeof(Button), typeof(LayoutElement), typeof(VerticalLayoutGroup), typeof(DiscipleListItemView));
        Image image = root.GetComponent<Image>();
        image.color = new Color(0.075f, 0.105f, 0.085f, 0.96f);
        LayoutElement element = root.GetComponent<LayoutElement>();
        element.minHeight = DiscipleListItemHeight;
        element.preferredHeight = DiscipleListItemHeight;
        VerticalLayoutGroup layout = root.GetComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(12, 12, 7, 7);
        layout.spacing = 3f;
        layout.childControlWidth = true;
        layout.childForceExpandWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandHeight = false;
        GameObject topRow = new GameObject("TopRow", typeof(RectTransform),
            typeof(HorizontalLayoutGroup), typeof(LayoutElement));
        topRow.transform.SetParent(root.transform, false);
        topRow.GetComponent<LayoutElement>().preferredHeight = 30f;
        HorizontalLayoutGroup topLayout = topRow.GetComponent<HorizontalLayoutGroup>();
        topLayout.spacing = 8f;
        topLayout.childControlWidth = true;
        topLayout.childControlHeight = true;
        topLayout.childForceExpandWidth = false;
        TMP_Text name = CreateText(topRow.transform, "弟子姓名", 20, font, 30);
        name.fontStyle = FontStyles.Bold;
        name.enableWordWrapping = false;
        name.overflowMode = TextOverflowModes.Ellipsis;
        name.GetComponent<LayoutElement>().flexibleWidth = 1f;
        TMP_Text state = CreateStatusTag(topRow.transform, "空闲", font, 62f);

        TMP_Text realm = CreateText(root.transform, "炼气一层", 14, font, 24);
        realm.color = new Color(0.70f, 0.74f, 0.66f, 1f);
        realm.enableWordWrapping = false;
        realm.overflowMode = TextOverflowModes.Ellipsis;
        LayoutElement realmSize = realm.GetComponent<LayoutElement>();
        realmSize.minWidth = 110f;
        realmSize.flexibleWidth = 1f;
        TMP_Text activity = CreateText(root.transform, "修炼 · 打坐炼化", 14, font, 24);
        activity.color = new Color(0.62f, 0.72f, 0.61f, 1f);
        activity.enableWordWrapping = false;
        activity.overflowMode = TextOverflowModes.Ellipsis;
        root.GetComponent<DiscipleListItemView>().Configure(name, realm, state,
            activity, image, root.GetComponent<Button>());
        string path = $"{DisciplePath}/DiscipleListItem.prefab";
        PrefabUtility.SaveAsPrefabAsset(root, path);
        Object.DestroyImmediate(root);
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        DiscipleListItemView view = prefab == null ? null : prefab.GetComponent<DiscipleListItemView>();
        if (view == null)
            throw new System.InvalidOperationException($"弟子列表项 Prefab 缺少 {nameof(DiscipleListItemView)}: {path}");
        return view;
    }

    private static DiscipleHistoryItemView BuildDiscipleHistoryItem(TMP_FontAsset font)
    {
        GameObject root = Panel(null, "DiscipleHistoryItem", new Color(0.055f, 0.095f, 0.073f, 0.98f));
        root.AddComponent<LayoutElement>().minHeight = 82f;
        root.AddComponent<DiscipleHistoryItemView>();
        HorizontalLayoutGroup layout = root.AddComponent<HorizontalLayoutGroup>();
        layout.padding = new RectOffset(10, 12, 9, 9);
        layout.spacing = 10f;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandHeight = true;
        Image marker = Panel(root.transform, "TimelineMarker", new Color(0.55f, 0.47f, 0.30f, 1f)).GetComponent<Image>();
        marker.gameObject.AddComponent<LayoutElement>().preferredWidth = 5f;
        GameObject content = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
        content.transform.SetParent(root.transform, false);
        content.GetComponent<LayoutElement>().flexibleWidth = 1f;
        VerticalLayoutGroup contentLayout = content.GetComponent<VerticalLayoutGroup>();
        contentLayout.spacing = 3f;
        contentLayout.childControlHeight = true;
        contentLayout.childForceExpandHeight = false;
        TMP_Text heading = CreateText(content.transform, "第 1 天 · 事件", 16, font, 25);
        heading.fontStyle = FontStyles.Bold;
        TMP_Text body = CreateText(content.transform, "履历内容", 14, font, 32);
        body.color = new Color(0.76f, 0.79f, 0.70f, 1f);
        body.alignment = TextAlignmentOptions.TopLeft;
        TMP_Text type = CreateStatusTag(root.transform, "事件", font, 58f);
        root.GetComponent<DiscipleHistoryItemView>().Configure(marker, type, heading, body);
        string path = $"{DisciplePath}/DiscipleHistoryItem.prefab";
        PrefabUtility.SaveAsPrefabAsset(root, path);
        Object.DestroyImmediate(root);
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        DiscipleHistoryItemView view = prefab == null ? null : prefab.GetComponent<DiscipleHistoryItemView>();
        if (view == null)
            throw new System.InvalidOperationException($"弟子履历 Prefab 缺少 {nameof(DiscipleHistoryItemView)}: {path}");
        return view;
    }

    private static GameObject BuildDiscipleCenter(TMP_FontAsset font, DiscipleListItemView listItem,
        DiscipleHistoryItemView historyItem)
    {
        GameObject root = Panel(null, "DiscipleCenter", new Color(0.022f, 0.047f, 0.038f, 0.99f));
        root.AddComponent<DiscipleCenterView>();
        HorizontalLayoutGroup columns = root.AddComponent<HorizontalLayoutGroup>();
        columns.padding = new RectOffset(14, 14, 14, 14);
        columns.spacing = 10f;
        columns.childControlWidth = true;
        columns.childControlHeight = true;
        columns.childForceExpandWidth = false;
        columns.childForceExpandHeight = true;

        GameObject left = Column(root.transform, "DiscipleList", 310f, 0f);
        AddPanelOutline(left);
        TMP_Text listTitle = CreateText(left.transform, "弟子名录", 23, font, 38);
        listTitle.fontStyle = FontStyles.Bold;
        RectTransform listContent = CreateScrollContent(left.transform, "DiscipleListScroll", out _);
        TMP_Text empty = CreateText(left.transform, "暂无弟子", 16, font, 38);

        GameObject center = Column(root.transform, "CharacterCenter", 0f, 1f);
        AddPanelOutline(center);
        RectTransform tabs = Panel(center.transform, "Tabs", new Color(0.045f, 0.085f, 0.064f, 1f)).GetComponent<RectTransform>();
        HorizontalLayoutGroup tabsLayout = tabs.gameObject.AddComponent<HorizontalLayoutGroup>();
        tabsLayout.spacing = UIComponentStyles.CompactTabSpacing;
        tabsLayout.childControlWidth = true;
        tabsLayout.childControlHeight = true;
        tabsLayout.childForceExpandWidth = false;
        tabsLayout.childForceExpandHeight = false;
        tabsLayout.childAlignment = TextAnchor.MiddleLeft;
        LayoutElement tabBarSize = tabs.gameObject.AddComponent<LayoutElement>();
        tabBarSize.minHeight = UIComponentStyles.CompactTabBarHeight;
        tabBarSize.preferredHeight = UIComponentStyles.CompactTabBarHeight;
        tabBarSize.flexibleHeight = 0f;
        string[] labels = { "概览", "能力", "关系", "成长", "经历" };
        Button[] tabButtons = labels.Select(label => CreateTabButton(tabs, label, font)).ToArray();

        GameObject pages = new GameObject("Pages", typeof(RectTransform), typeof(LayoutElement));
        pages.transform.SetParent(center.transform, false);
        pages.GetComponent<LayoutElement>().flexibleHeight = 1f;
        GameObject[] tabPages = new GameObject[5];

        RectTransform overviewContent = CreateScrollContent(pages.transform, "概览", out GameObject overviewRoot);
        Stretch(overviewRoot.GetComponent<RectTransform>());
        VerticalLayoutGroup overviewLayout = overviewContent.GetComponent<VerticalLayoutGroup>();
        overviewLayout.padding = new RectOffset(18, 18, 16, 16);
        overviewLayout.spacing = 10f;
        TMP_Text name = CreateText(overviewContent, "弟子姓名", 28, font, 40f);
        name.fontStyle = FontStyles.Bold;
        name.enableWordWrapping = false;
        name.overflowMode = TextOverflowModes.Ellipsis;

        GameObject identityRow = CreateOverviewRow(overviewContent, "IdentityRow");
        TMP_Text identityText = CreateText(identityRow.transform, "身份：宗门弟子", 16, font, 28f);
        identityText.GetComponent<LayoutElement>().flexibleWidth = 1f;
        TMP_Text state = CreateStatusTag(identityRow.transform, "空闲", font, 68f);

        GameObject ageRow = CreateOverviewRow(overviewContent, "AgeRow");
        TMP_Text ageText = CreateText(ageRow.transform, "年龄：15", 16, font, 28f);
        ageText.GetComponent<LayoutElement>().flexibleWidth = 1f;
        TMP_Text health = CreateStatusTag(ageRow.transform, "健康", font, 68f);
        TMP_Text realmText = CreateText(overviewContent, "境界：炼气一层", 16, font, 30f);

        GameObject divider = Panel(overviewContent, "Divider", new Color(0.38f, 0.31f, 0.16f, 0.55f));
        divider.AddComponent<LayoutElement>().preferredHeight = 1f;
        CreateProgressRow(overviewContent, "纳气", font, new Color(0.29f, 0.55f, 0.39f, 1f),
            out Image naqiFill, out TMP_Text naqiValue);
        CreateProgressRow(overviewContent, "功法理解", font, new Color(0.53f, 0.43f, 0.22f, 1f),
            out Image masteryFill, out TMP_Text masteryValue, 68f, 100f);
        TMP_Text mentalText = CreateText(overviewContent, "主修功法：未修习\n心境：100 / 100", 16, font, 54f);
        mentalText.enableWordWrapping = false;
        TMP_Text dailyAuraText = CreateText(overviewContent, "当前灵气：0 / 50　控制 0　疲劳 0", 16, font, 30f);
        AttachItemUseSection(root.GetComponent<DiscipleCenterView>(), overviewContent, font, EnsureDiscipleItemUseRow(font));
        tabPages[0] = overviewRoot;

        TMP_Text[] pageTexts = new TMP_Text[2];
        for (int index = 0; index < 2; index++)
        {
            int tabIndex = index + 1;
            RectTransform content = CreateScrollContent(pages.transform, labels[tabIndex], out GameObject scrollRoot);
            Stretch(scrollRoot.GetComponent<RectTransform>());
            TMP_Text pageText = CreateText(content, string.Empty, 16, font, 36);
            pageText.alignment = TextAlignmentOptions.TopLeft;
            pageText.enableWordWrapping = true;
            pageText.overflowMode = TextOverflowModes.Overflow;
            pageText.GetComponent<LayoutElement>().preferredHeight = -1f;
            pageText.GetComponent<LayoutElement>().minHeight = 36f;
            pageTexts[index] = pageText;
            tabPages[tabIndex] = scrollRoot;
        }
        RectTransform growthContent = CreateScrollContent(pages.transform, "成长", out GameObject growthRoot);
        Stretch(growthRoot.GetComponent<RectTransform>());
        GameObject growthControls = new GameObject("GrowthPeriodControls", typeof(RectTransform),
            typeof(HorizontalLayoutGroup), typeof(LayoutElement));
        growthControls.transform.SetParent(growthContent, false);
        growthControls.GetComponent<LayoutElement>().preferredHeight = UIComponentStyles.CompactControlHeight;
        HorizontalLayoutGroup growthControlsLayout = growthControls.GetComponent<HorizontalLayoutGroup>();
        growthControlsLayout.spacing = 8f;
        growthControlsLayout.childControlWidth = true;
        growthControlsLayout.childControlHeight = true;
        growthControlsLayout.childForceExpandWidth = false;
        Button previousGrowth = CreateButton(growthControls.transform, "上一月", font);
        ConfigureCompactActionButton(previousGrowth, 86f);
        TMP_Text growthPeriod = CreateText(growthControls.transform, "第1年·第1月（本月已结算）", 16, font,
            UIComponentStyles.CompactControlHeight);
        growthPeriod.alignment = TextAlignmentOptions.Center;
        growthPeriod.GetComponent<LayoutElement>().flexibleWidth = 1f;
        Button nextGrowth = CreateButton(growthControls.transform, "下一月", font);
        ConfigureCompactActionButton(nextGrowth, 86f);
        TMP_Text growthText = CreateText(growthContent, "本月尚无已结算成长记录。", 16, font, 420f);
        growthText.alignment = TextAlignmentOptions.TopLeft;
        growthText.enableWordWrapping = true;
        growthText.overflowMode = TextOverflowModes.Overflow;
        growthText.GetComponent<LayoutElement>().preferredHeight = 420f;
        tabPages[3] = growthRoot;

        RectTransform historyContent = CreateScrollContent(pages.transform, "经历", out GameObject historyRoot);
        Stretch(historyRoot.GetComponent<RectTransform>());
        TMP_Text historyEmpty = CreateText(historyContent, "暂无关键经历。", 16, font, 38);
        historyEmpty.alignment = TextAlignmentOptions.TopLeft;
        tabPages[4] = historyRoot;

        GameObject right = Column(root.transform, "CultivationObservation", 360f, 0f);
        AddPanelOutline(right);
        TMP_Text observationTitle = CreateText(right.transform, "培养观察", 23, font, 38);
        observationTitle.fontStyle = FontStyles.Bold;
        TMP_Text currentAction = CreateObservationCard(right.transform, "当前行动", "暂无当前行动", font,
            new Color(0.09f, 0.16f, 0.12f, 1f), 106f);
        TMP_Text currentPlan = CreateObservationCard(right.transform, "循环计划", "未绑定计划（全部自由）", font,
            new Color(0.075f, 0.13f, 0.10f, 1f), 180f);
        TMP_Text nextPlan = CreateObservationCard(right.transform, "明日安排", "自由活动", font,
            new Color(0.075f, 0.13f, 0.10f, 1f), 132f);
        GameObject spacer = new GameObject("FlexibleSpace", typeof(RectTransform), typeof(LayoutElement));
        spacer.transform.SetParent(right.transform, false);
        spacer.GetComponent<LayoutElement>().flexibleHeight = 1f;

        root.GetComponent<DiscipleCenterView>().Configure(listContent, listItem, empty, name, realmText,
            ageText, state, health, naqiFill, naqiValue, masteryFill, masteryValue,
            mentalText, dailyAuraText, pageTexts[0], pageTexts[1], growthText, growthPeriod,
            previousGrowth, nextGrowth, historyContent, historyItem, historyEmpty,
            currentAction, currentPlan, nextPlan, tabButtons, tabPages);
        string path = $"{DisciplePath}/DiscipleCenter.prefab";
        PrefabUtility.SaveAsPrefabAsset(root, path);
        Object.DestroyImmediate(root);
        return AssetDatabase.LoadAssetAtPath<GameObject>(path);
    }

    private static GameObject BuildMonthlyPlan(TMP_FontAsset font)
    {
        GameObject root = Panel(null, "MonthlyPlan", new Color(0.022f, 0.047f, 0.038f, 0.99f));
        MonthlyPlanPanel view = root.AddComponent<MonthlyPlanPanel>();
        VerticalLayoutGroup page = root.AddComponent<VerticalLayoutGroup>();
        page.padding = new RectOffset(14, 14, 14, 14);
        page.spacing = 10f;
        page.childControlWidth = true;
        page.childControlHeight = true;
        page.childForceExpandWidth = true;
        page.childForceExpandHeight = false;

        GameObject main = new GameObject("MainWorkspace", typeof(RectTransform),
            typeof(HorizontalLayoutGroup), typeof(LayoutElement));
        main.transform.SetParent(root.transform, false);
        main.GetComponent<LayoutElement>().flexibleHeight = 1f;
        HorizontalLayoutGroup columns = main.GetComponent<HorizontalLayoutGroup>();
        columns.spacing = 10f;
        columns.childControlWidth = true;
        columns.childControlHeight = true;
        columns.childForceExpandWidth = false;
        columns.childForceExpandHeight = true;

        GameObject left = Column(main.transform, "TemplateLibrary", 260f, 0f);
        AddPanelOutline(left);
        TMP_Text leftTitle = CreateText(left.transform, "计划模板列表", 21f, font, 34f);
        leftTitle.fontStyle = FontStyles.Bold;
        Button create = CreateButton(left.transform, "＋ 新建计划模板", font);
        Button balanced = CreateButton(left.transform, "＋ 均衡安排", font);
        TMP_Text presetHelp = CreateText(left.transform, "21日修炼 / 4日宗务 / 5日自由\n创建新模板后，选择要绑定的弟子。", 13f, font, 46f);
        presetHelp.color = new Color(0.68f, 0.71f, 0.63f, 1f);
        RectTransform templateList = CreateScrollContent(left.transform, "TemplateScroll", out _);
        TMP_Text emptyTemplates = CreateText(templateList, "暂无计划模板", 15f, font, 38f);

        GameObject center = Column(main.transform, "TemplateEditor", 0f, 1f);
        AddPanelOutline(center);
        TMP_Text editorTitle = CreateText(center.transform, "编辑计划模板", 21f, font, 34f);
        editorTitle.fontStyle = FontStyles.Bold;
        GameObject nameRow = new GameObject("NameRow", typeof(RectTransform),
            typeof(HorizontalLayoutGroup), typeof(LayoutElement));
        nameRow.transform.SetParent(center.transform, false);
        LayoutElement nameRowSize = nameRow.GetComponent<LayoutElement>();
        nameRowSize.minHeight = UIComponentStyles.CompactControlHeight;
        nameRowSize.preferredHeight = UIComponentStyles.CompactControlHeight;
        nameRowSize.flexibleHeight = 0f;
        HorizontalLayoutGroup nameLayout = nameRow.GetComponent<HorizontalLayoutGroup>();
        nameLayout.spacing = 7f;
        nameLayout.childControlWidth = true;
        nameLayout.childControlHeight = true;
        nameLayout.childForceExpandWidth = false;
        nameLayout.childForceExpandHeight = false;
        TMP_Text nameLabel = CreateText(nameRow.transform, "计划名称", 15f, font, 42f);
        nameLabel.GetComponent<LayoutElement>().preferredWidth = 72f;
        TMP_InputField nameInput = CreateInputField(nameRow.transform, "计划模板名称", font);
        LayoutElement inputSize = nameInput.GetComponent<LayoutElement>();
        inputSize.minWidth = 240f;
        inputSize.preferredWidth = UIComponentStyles.CompactInputWidth;
        inputSize.flexibleWidth = 0f;
        Button rename = CreateButton(nameRow.transform, "重命名", font);
        Button copy = CreateButton(nameRow.transform, "复制", font);
        Button delete = CreateButton(nameRow.transform, "删除", font);
        ConfigureCompactActionButton(rename, 86f);
        ConfigureCompactActionButton(copy, UIComponentStyles.CompactActionButtonWidth);
        ConfigureCompactActionButton(delete, UIComponentStyles.CompactActionButtonWidth);
        GameObject nameSpacer = new GameObject("FlexibleSpace", typeof(RectTransform), typeof(LayoutElement));
        nameSpacer.transform.SetParent(nameRow.transform, false);
        nameSpacer.GetComponent<LayoutElement>().flexibleWidth = 1f;

        TMP_Text cycleTitle = CreateText(center.transform, "一、月度日程安排（30日循环）", 18f, font, 30f);
        cycleTitle.fontStyle = FontStyles.Bold;
        GameObject brushes = new GameObject("Brushes", typeof(RectTransform),
            typeof(HorizontalLayoutGroup), typeof(LayoutElement));
        brushes.transform.SetParent(center.transform, false);
        LayoutElement brushRowSize = brushes.GetComponent<LayoutElement>();
        brushRowSize.minHeight = UIComponentStyles.CompactControlHeight;
        brushRowSize.preferredHeight = UIComponentStyles.CompactControlHeight;
        brushRowSize.flexibleHeight = 0f;
        HorizontalLayoutGroup brushLayout = brushes.GetComponent<HorizontalLayoutGroup>();
        brushLayout.spacing = UIComponentStyles.CompactTabSpacing;
        brushLayout.childControlWidth = true;
        brushLayout.childControlHeight = true;
        brushLayout.childForceExpandWidth = false;
        brushLayout.childForceExpandHeight = false;
        brushLayout.childAlignment = TextAnchor.MiddleLeft;
        TMP_Text brushLabel = CreateText(brushes.transform, "画笔", 15f, font,
            UIComponentStyles.CompactControlHeight);
        LayoutElement brushLabelSize = brushLabel.GetComponent<LayoutElement>();
        brushLabelSize.minWidth = 48f;
        brushLabelSize.preferredWidth = 48f;
        brushLabelSize.flexibleWidth = 0f;
        Button trainingBrush = CreateTabButton(brushes.transform, "修炼", font);
        Button dutyBrush = CreateTabButton(brushes.transform, "宗务", font);
        Button freeBrush = CreateTabButton(brushes.transform, "自由", font);
        TMP_Text planSummary = CreateText(center.transform, "新建计划模板后，可编辑30日循环日程。", 14f, font, 28f);
        planSummary.color = new Color(0.68f, 0.71f, 0.63f, 1f);

        GameObject calendar = Panel(center.transform, "CalendarGrid", new Color(0.025f, 0.055f, 0.043f, 0.85f));
        LayoutElement calendarSize = calendar.AddComponent<LayoutElement>();
        calendarSize.minHeight = 216f;
        calendarSize.preferredHeight = 216f;
        GridLayoutGroup grid = calendar.AddComponent<GridLayoutGroup>();
        grid.padding = new RectOffset(8, 8, 6, 6);
        grid.spacing = new Vector2(5f, 5f);
        grid.cellSize = new Vector2(58f, 64f);
        grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        grid.constraintCount = 10;
        grid.childAlignment = TextAnchor.UpperCenter;

        TMP_Text help = CreateText(center.transform,
            "先选择画笔；单击日期应用当前画笔，按住并经过多个日期可连续绘制。任务执行优先，但不会改写模板。",
            13f, font, 34f);
        help.color = new Color(0.62f, 0.68f, 0.59f, 1f);

        GameObject right = Column(main.transform, "DiscipleBindings", 280f, 0f);
        AddPanelOutline(right);
        TMP_Text bindingTitle = CreateText(right.transform, "二、绑定弟子", 21f, font, 34f);
        bindingTitle.fontStyle = FontStyles.Bold;
        TMP_Text bindingSummary = CreateText(right.transform, "已绑定：0 / 无限制", 15f, font, 30f);
        Button addDisciple = CreateButton(right.transform, "＋ 添加弟子", font);
        ConfigureCompactActionButton(addDisciple, 128f);
        RectTransform discipleList = CreateScrollContent(right.transform, "DiscipleScroll", out _);
        GameObject picker = Column(right.transform, "DisciplePicker", 0f, 0f);
        LayoutElement pickerSize = picker.GetComponent<LayoutElement>();
        pickerSize.minHeight = 190f;
        pickerSize.preferredHeight = 190f;
        pickerSize.flexibleHeight = 0f;
        TMP_Text pickerTitle = CreateText(picker.transform, "选择要绑定的弟子", 15f, font, 28f);
        pickerTitle.fontStyle = FontStyles.Bold;
        RectTransform pickerList = CreateScrollContent(picker.transform, "CandidateScroll", out _);
        picker.SetActive(false);
        TMP_Text bindingHelp = CreateText(right.transform,
            "已绑定弟子显示在上方。每名弟子只能绑定一个模板；从其他模板选择弟子时会转绑。",
            13f, font, 76f);
        bindingHelp.color = new Color(0.62f, 0.68f, 0.59f, 1f);

        GameObject advanced = Panel(root.transform, "AdvancedCultivationPlaceholder",
            new Color(0.045f, 0.082f, 0.063f, 0.96f));
        AddPanelOutline(advanced);
        advanced.AddComponent<LayoutElement>().preferredHeight = 56f;
        TMP_Text advancedText = CreateText(advanced.transform,
            "三、高级修行策略（后续阶段）　　条件节点与策略分支暂未开放", 16f, font, 56f);
        advancedText.fontStyle = FontStyles.Bold;
        Stretch(advancedText.rectTransform);
        advancedText.rectTransform.offsetMin = new Vector2(16f, 0f);
        advancedText.rectTransform.offsetMax = new Vector2(-16f, 0f);

        view.Configure(templateList, emptyTemplates, nameInput, calendar.GetComponent<RectTransform>(),
            planSummary, discipleList, bindingSummary, picker, pickerList, create, copy, rename, delete,
            trainingBrush, dutyBrush, freeBrush, addDisciple, font, balanced);
        string path = $"{MonthlyPlanPath}/MonthlyPlan.prefab";
        PrefabUtility.SaveAsPrefabAsset(root, path);
        Object.DestroyImmediate(root);
        return AssetDatabase.LoadAssetAtPath<GameObject>(path);
    }

    private static GameObject BuildMonthlyReport(TMP_FontAsset font)
    {
        GameObject root = Panel(null, "MonthlyReport", new Color(0.022f, 0.047f, 0.038f, 0.99f));
        MonthlyReportView view = root.AddComponent<MonthlyReportView>();
        VerticalLayoutGroup page = root.AddComponent<VerticalLayoutGroup>();
        page.padding = new RectOffset(18, 18, 16, 16);
        page.spacing = 10f;
        page.childControlWidth = true;
        page.childControlHeight = true;
        page.childForceExpandWidth = true;
        page.childForceExpandHeight = false;

        GameObject header = new GameObject("Header", typeof(RectTransform), typeof(HorizontalLayoutGroup),
            typeof(LayoutElement));
        header.transform.SetParent(root.transform, false);
        LayoutElement headerSize = header.GetComponent<LayoutElement>();
        headerSize.minHeight = 48f;
        headerSize.preferredHeight = 48f;
        headerSize.flexibleHeight = 0f;
        HorizontalLayoutGroup headerLayout = header.GetComponent<HorizontalLayoutGroup>();
        headerLayout.spacing = 8f;
        headerLayout.childAlignment = TextAnchor.MiddleLeft;
        headerLayout.childControlWidth = true;
        headerLayout.childControlHeight = true;
        headerLayout.childForceExpandWidth = false;
        headerLayout.childForceExpandHeight = false;
        TMP_Text title = CreateText(header.transform, "宗门月报", 26f, font, 48f);
        title.fontStyle = FontStyles.Bold;
        title.GetComponent<LayoutElement>().flexibleWidth = 1f;
        Button close = CreateButton(header.transform, "关闭", font);
        ConfigureCompactActionButton(close, 78f);

        GameObject controls = new GameObject("PeriodControls", typeof(RectTransform),
            typeof(HorizontalLayoutGroup), typeof(LayoutElement));
        controls.transform.SetParent(root.transform, false);
        LayoutElement controlsSize = controls.GetComponent<LayoutElement>();
        controlsSize.minHeight = UIComponentStyles.CompactControlHeight;
        controlsSize.preferredHeight = UIComponentStyles.CompactControlHeight;
        controlsSize.flexibleHeight = 0f;
        HorizontalLayoutGroup controlsLayout = controls.GetComponent<HorizontalLayoutGroup>();
        controlsLayout.spacing = 8f;
        controlsLayout.childAlignment = TextAnchor.MiddleLeft;
        controlsLayout.childControlWidth = true;
        controlsLayout.childControlHeight = true;
        controlsLayout.childForceExpandWidth = false;
        controlsLayout.childForceExpandHeight = false;
        Button previous = CreateButton(controls.transform, "上一月", font);
        ConfigureCompactActionButton(previous, 86f);
        TMP_Text period = CreateText(controls.transform, "暂无已完成月份", 16f, font,
            UIComponentStyles.CompactControlHeight);
        period.alignment = TextAlignmentOptions.Center;
        period.GetComponent<LayoutElement>().flexibleWidth = 1f;
        Button next = CreateButton(controls.transform, "下一月", font);
        ConfigureCompactActionButton(next, 86f);
        Button toggle = CreateButton(controls.transform, "查看全部弟子", font);
        ConfigureCompactActionButton(toggle, 128f);
        TMP_Text toggleText = toggle.GetComponentInChildren<TMP_Text>(true);

        RectTransform content = CreateScrollContent(root.transform, "MonthlyReportScroll", out GameObject scrollRoot);
        scrollRoot.GetComponent<LayoutElement>().flexibleHeight = 1f;
        TMP_Text contentText = CreateText(content, "完成首个30日结算后生成月报。", 16f, font, 400f);
        contentText.alignment = TextAlignmentOptions.TopLeft;
        contentText.enableWordWrapping = true;
        contentText.overflowMode = TextOverflowModes.Overflow;
        contentText.GetComponent<LayoutElement>().preferredHeight = -1f;
        contentText.GetComponent<LayoutElement>().minHeight = 80f;

        view.Configure(title, period, contentText, previous, next, toggle, toggleText, close);
        string path = $"{MonthlyReportPath}/MonthlyReport.prefab";
        PrefabUtility.SaveAsPrefabAsset(root, path);
        Object.DestroyImmediate(root);
        return AssetDatabase.LoadAssetAtPath<GameObject>(path);
    }

    private static void BuildUiRoot(TMP_FontAsset font, UITheme theme, GameObject discipleCenter,
        GameObject monthlyPlan, GameObject monthlyReport)
    {
        GameObject root = new GameObject("UIRoot", typeof(UIManager));

        GameObject hudCanvas = CanvasRoot(root.transform, "GlobalHudCanvas", 100);
        GlobalHudView hud = hudCanvas.AddComponent<GlobalHudView>();
        GameObject shell = new GameObject("ShellRoot", typeof(RectTransform));
        shell.transform.SetParent(hudCanvas.transform, false);
        Stretch(shell.GetComponent<RectTransform>());

        GameObject top = Panel(shell.transform, "TopBar", new Color(0.028f, 0.060f, 0.047f, 0.985f));
        RectTransform topRect = top.GetComponent<RectTransform>();
        topRect.anchorMin = new Vector2(0f, 0.93f); topRect.anchorMax = Vector2.one;
        topRect.offsetMin = topRect.offsetMax = Vector2.zero;
        HorizontalLayoutGroup topLayout = top.AddComponent<HorizontalLayoutGroup>();
        topLayout.padding = new RectOffset(18, 18, 8, 8);
        topLayout.spacing = 8f;
        topLayout.childAlignment = TextAnchor.MiddleCenter;
        topLayout.childControlWidth = true;
        topLayout.childControlHeight = true;
        topLayout.childForceExpandWidth = false;
        GameObject sectGroup = CreateTopGroup(top.transform, "SectGroup", 190f, Color.clear);
        TMP_Text sectName = CreateText(sectGroup.transform, "未立宗", 21, font, 44);
        sectName.fontStyle = FontStyles.Bold;
        sectName.GetComponent<LayoutElement>().flexibleWidth = 1f;
        TMP_Text context = CreateText(top.transform, "世界地图", 22, font, 50);
        context.alignment = TextAlignmentOptions.Center;
        context.GetComponent<LayoutElement>().flexibleWidth = 1f;
        GameObject resourceGroup = CreateTopGroup(top.transform, "ResourceGroup", 245f, Color.clear);
        resourceGroup.GetComponent<LayoutElement>().flexibleWidth = 1f;
        TMP_Text resources = CreateText(resourceGroup.transform, "灵石 0　材料 0　弟子 0", 15, font, 44);
        resources.GetComponent<LayoutElement>().flexibleWidth = 1f;
        GameObject progressGroup = CreateTopGroup(top.transform, "ProgressGroup", 250f, Color.clear);
        Button eventButton = CreateButton(progressGroup.transform, "事件 0", font);
        ConfigureHudButton(eventButton, 76f);
        TMP_Text day = CreateText(progressGroup.transform, "第1年·第1月·第1日　今日0%", 15, font, 44);
        day.GetComponent<LayoutElement>().preferredWidth = 158f;
        GameObject actionGroup = CreateTopGroup(top.transform, "ActionGroup", 310f, Color.clear);
        Button endDay = CreateButton(actionGroup.transform, "暂停", font);
        ConfigureHudButton(endDay, 54f);
        Button settlement = CreateButton(actionGroup.transform, "结算", font);
        ConfigureHudButton(settlement, 62f);
        Button speed1 = CreateButton(actionGroup.transform, "×1", font);
        ConfigureHudButton(speed1, 48f);
        Button speed2 = CreateButton(actionGroup.transform, "×2", font);
        ConfigureHudButton(speed2, 48f);
        Button speed4 = CreateButton(actionGroup.transform, "×4", font);
        ConfigureHudButton(speed4, 48f);

        GameObject rail = Panel(shell.transform, "NavigationRail", new Color(0.028f, 0.060f, 0.047f, 0.985f));
        RectTransform railRect = rail.GetComponent<RectTransform>();
        railRect.anchorMin = new Vector2(0f, 0.93f); railRect.anchorMax = new Vector2(0.06f, 0.93f);
        railRect.pivot = new Vector2(0.5f, 1f);
        railRect.anchoredPosition = Vector2.zero;
        railRect.sizeDelta = new Vector2(0f, 356f);
        VerticalLayoutGroup railLayout = rail.AddComponent<VerticalLayoutGroup>();
        railLayout.padding = new RectOffset(8, 8, 12, 12);
        railLayout.spacing = 4f;
        railLayout.childControlWidth = true;
        railLayout.childForceExpandWidth = true;
        railLayout.childControlHeight = true;
        railLayout.childForceExpandHeight = false;
        Button map = NavigationButton(rail.transform, "地图", font);
        Button sect = NavigationButton(rail.transform, "宗门", font);
        Button disciple = NavigationButton(rail.transform, "弟子", font);
        Button plan = NavigationButton(rail.transform, "计划", font);
        Button mission = NavigationButton(rail.transform, "任务", font);
        Button resource = NavigationButton(rail.transform, "资源", font);

        Button returnButton = CreateButton(shell.transform, "返回地图", font);
        RectTransform returnRect = returnButton.GetComponent<RectTransform>();
        returnRect.anchorMin = returnRect.anchorMax = new Vector2(1f, 0f);
        returnRect.pivot = new Vector2(1f, 0f);
        returnRect.anchoredPosition = new Vector2(-24f, 24f);
        returnRect.sizeDelta = new Vector2(150f, 48f);
        Canvas returnCanvas = returnButton.gameObject.AddComponent<Canvas>();
        returnCanvas.overrideSorting = true;
        returnCanvas.sortingOrder = 3900;
        returnButton.gameObject.AddComponent<GraphicRaycaster>();
        returnButton.gameObject.SetActive(false);

        GameObject screenCanvas = CanvasRoot(root.transform, "ScreenCanvas", 2000);
        GameObject screenLayer = new GameObject("ScreenLayer", typeof(RectTransform));
        screenLayer.transform.SetParent(screenCanvas.transform, false);
        RectTransform screenRect = screenLayer.GetComponent<RectTransform>();
        screenRect.anchorMin = new Vector2(0.06f, 0f); screenRect.anchorMax = new Vector2(1f, 0.93f);
        screenRect.offsetMin = screenRect.offsetMax = Vector2.zero;

        GameObject modalCanvas = CanvasRoot(root.transform, "ModalCanvas", 4000);
        GameObject modalLayer = new GameObject("ModalLayer", typeof(RectTransform));
        modalLayer.transform.SetParent(modalCanvas.transform, false);
        Stretch(modalLayer.GetComponent<RectTransform>());

        GameObject overlayCanvas = CanvasRoot(root.transform, "OverlayCanvas", 6000);
        GameObject overlayLayer = new GameObject("OverlayLayer", typeof(RectTransform));
        overlayLayer.transform.SetParent(overlayCanvas.transform, false);
        Stretch(overlayLayer.GetComponent<RectTransform>());

        hud.Configure(shell, sectName, context, resources, eventButton.GetComponentInChildren<TMP_Text>(),
            day, map, sect, disciple, plan, mission, resource, eventButton, endDay, returnButton);
        hud.ConfigureTimeControls(settlement, speed1, speed2, speed4);
        root.GetComponent<UIManager>().Configure(screenLayer.transform, modalLayer.transform,
            overlayLayer.transform, hud, theme, new[]
            {
                new UIWindowRegistration
                {
                    id = UIWindowId.DiscipleCenter,
                    title = "弟子中心",
                    layer = UIWindowLayer.Screen,
                    escapePolicy = UIEscapePolicy.Allowed,
                    blocksWorldInput = true,
                    cacheInstance = true,
                    prefab = discipleCenter
                },
                new UIWindowRegistration
                {
                    id = UIWindowId.MonthlyPlan,
                    title = "月计划",
                    layer = UIWindowLayer.Screen,
                    escapePolicy = UIEscapePolicy.Allowed,
                    blocksWorldInput = true,
                    cacheInstance = true,
                    prefab = monthlyPlan
                },
                new UIWindowRegistration
                {
                    id = UIWindowId.MonthlyReport,
                    title = "宗门月报",
                    layer = UIWindowLayer.Screen,
                    escapePolicy = UIEscapePolicy.Allowed,
                    blocksWorldInput = true,
                    cacheInstance = true,
                    prefab = monthlyReport
                }
            });
        PrefabUtility.SaveAsPrefabAsset(root, RootPath);
        Object.DestroyImmediate(root);
    }

    private static void MigrateSampleScene()
    {
        Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        UIManager oldManager = Resources.FindObjectsOfTypeAll<UIManager>()
            .FirstOrDefault(item => item != null && item.gameObject.scene == scene);
        LegacySceneUiRegistry registry = Resources.FindObjectsOfTypeAll<LegacySceneUiRegistry>()
            .FirstOrDefault(item => item != null && item.gameObject.scene == scene);
        if (oldManager != null)
        {
            SerializedObject serialized = new SerializedObject(oldManager);
            SerializedProperty panels = serialized.FindProperty("panels");
            List<GameObject> legacyPanels = new List<GameObject>();
            for (int index = 0; panels != null && index < panels.arraySize; index++)
            {
                GameObject panel = panels.GetArrayElementAtIndex(index).objectReferenceValue as GameObject;
                if (panel != null) legacyPanels.Add(panel);
            }
            GameObject registryObject = oldManager.gameObject;
            registry = registryObject.GetComponent<LegacySceneUiRegistry>() ??
                       registryObject.AddComponent<LegacySceneUiRegistry>();
            registry.Configure(legacyPanels);
            RetargetLegacyButtonCalls(scene, oldManager, registry);
            Object.DestroyImmediate(oldManager);
            registryObject.name = "LegacyUIRegistry";
            EditorUtility.SetDirty(registryObject);
        }
        if (registry != null) RetargetLegacyButtonCalls(scene, null, registry);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
    }

    private static void RetargetLegacyButtonCalls(Scene scene, UIManager oldManager,
        LegacySceneUiRegistry registry)
    {
        foreach (Button button in Resources.FindObjectsOfTypeAll<Button>()
                     .Where(item => item != null && item.gameObject.scene == scene))
        {
            SerializedObject serialized = new SerializedObject(button);
            SerializedProperty calls = serialized.FindProperty("m_OnClick.m_PersistentCalls.m_Calls");
            bool changed = false;
            for (int index = 0; calls != null && index < calls.arraySize; index++)
            {
                SerializedProperty call = calls.GetArrayElementAtIndex(index);
                SerializedProperty target = call.FindPropertyRelative("m_Target");
                SerializedProperty targetType = call.FindPropertyRelative("m_TargetAssemblyTypeName");
                SerializedProperty method = call.FindPropertyRelative("m_MethodName");
                bool wasOldManager = oldManager != null && target.objectReferenceValue == oldManager;
                bool isMissingManagerCall = target.objectReferenceValue == null &&
                    targetType.stringValue == "UIManager, Assembly-CSharp" && method.stringValue == "OpenPanel";
                if (!wasOldManager && !isMissingManagerCall) continue;
                target.objectReferenceValue = registry;
                targetType.stringValue = "LegacySceneUiRegistry, Assembly-CSharp";
                changed = true;
            }
            if (changed) serialized.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    private static GameObject CanvasRoot(Transform parent, string name, int order)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Canvas),
            typeof(CanvasScaler), typeof(GraphicRaycaster));
        go.transform.SetParent(parent, false);
        Canvas canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = order;
        CanvasScaler scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        return go;
    }

    private static GameObject Column(Transform parent, string name, float width, float flexibleWidth)
    {
        GameObject column = Panel(parent, name, new Color(0.038f, 0.078f, 0.059f, 0.985f));
        column.AddComponent<VerticalLayoutGroup>();
        VerticalLayoutGroup layout = column.GetComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(14, 14, 14, 14);
        layout.spacing = 10f;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        LayoutElement element = column.AddComponent<LayoutElement>();
        element.preferredWidth = width;
        element.flexibleWidth = flexibleWidth;
        element.flexibleHeight = 1f;
        return column;
    }

    private static GameObject CreateOverviewRow(Transform parent, string name)
    {
        GameObject row = new GameObject(name, typeof(RectTransform),
            typeof(HorizontalLayoutGroup), typeof(LayoutElement));
        row.transform.SetParent(parent, false);
        row.GetComponent<LayoutElement>().preferredHeight = 28f;
        HorizontalLayoutGroup layout = row.GetComponent<HorizontalLayoutGroup>();
        layout.spacing = 10f;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;
        layout.childAlignment = TextAnchor.MiddleLeft;
        return row;
    }

    private static TMP_Text CreateStatusTag(Transform parent, string value, TMP_FontAsset font, float width)
    {
        GameObject tag = Panel(parent, value + "Tag", new Color(0.13f, 0.34f, 0.23f, 1f));
        LayoutElement layout = tag.AddComponent<LayoutElement>();
        layout.minWidth = width;
        layout.preferredWidth = width;
        layout.flexibleWidth = 0f;
        layout.preferredHeight = 24f;
        TMP_Text text = CreateText(tag.transform, value, 13, font, 24f);
        text.alignment = TextAlignmentOptions.Center;
        text.enableWordWrapping = false;
        text.overflowMode = TextOverflowModes.Ellipsis;
        Stretch(text.rectTransform);
        return text;
    }

    private static void CreateProgressRow(Transform parent, string label, TMP_FontAsset font, Color color,
        out Image fill, out TMP_Text value, float labelWidth = 38f, float valueWidth = 50f)
    {
        GameObject row = new GameObject(label + "Progress", typeof(RectTransform),
            typeof(HorizontalLayoutGroup), typeof(LayoutElement));
        row.transform.SetParent(parent, false);
        row.GetComponent<LayoutElement>().preferredHeight = 20f;
        HorizontalLayoutGroup rowLayout = row.GetComponent<HorizontalLayoutGroup>();
        rowLayout.spacing = 7f;
        rowLayout.childControlWidth = true;
        rowLayout.childControlHeight = true;
        rowLayout.childForceExpandWidth = false;
        TMP_Text labelText = CreateText(row.transform, label, 13, font, 20f);
        labelText.color = new Color(0.66f, 0.70f, 0.62f, 1f);
        labelText.enableWordWrapping = false;
        LayoutElement labelSize = labelText.GetComponent<LayoutElement>();
        labelSize.minWidth = labelWidth;
        labelSize.preferredWidth = labelWidth;
        labelSize.flexibleWidth = 0f;
        GameObject bar = Panel(row.transform, label + "Bar", new Color(0.025f, 0.050f, 0.040f, 1f));
        LayoutElement barSize = bar.AddComponent<LayoutElement>();
        barSize.minWidth = 90f;
        barSize.flexibleWidth = 1f;
        fill = Panel(bar.transform, "Fill", color).GetComponent<Image>();
        fill.rectTransform.anchorMax = new Vector2(0f, 1f);
        value = CreateText(row.transform, "0.0%", 12, font, 20f);
        value.alignment = TextAlignmentOptions.MidlineRight;
        value.enableWordWrapping = false;
        value.overflowMode = TextOverflowModes.Ellipsis;
        LayoutElement valueSize = value.GetComponent<LayoutElement>();
        valueSize.minWidth = valueWidth;
        valueSize.preferredWidth = valueWidth;
        valueSize.flexibleWidth = 0f;
    }

    private static TMP_Text CreateObservationCard(Transform parent, string title, string body,
        TMP_FontAsset font, Color color, float height)
    {
        GameObject card = Panel(parent, title + "Card", color);
        LayoutElement cardSize = card.AddComponent<LayoutElement>();
        cardSize.minHeight = height;
        cardSize.preferredHeight = height;
        AddPanelOutline(card);
        VerticalLayoutGroup layout = card.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(12, 12, 10, 10);
        layout.spacing = 7f;
        layout.childControlHeight = true;
        layout.childForceExpandHeight = false;
        TMP_Text heading = CreateText(card.transform, title, 17, font, 27f);
        heading.fontStyle = FontStyles.Bold;
        heading.color = new Color(0.72f, 0.62f, 0.36f, 1f);
        TMP_Text content = CreateText(card.transform, body, 15, font, height - 54f);
        content.alignment = TextAlignmentOptions.TopLeft;
        content.enableWordWrapping = true;
        content.enableAutoSizing = true;
        content.fontSizeMin = 11f;
        content.fontSizeMax = 15f;
        content.overflowMode = TextOverflowModes.Ellipsis;
        return content;
    }

    private static void AddPanelOutline(GameObject panel)
    {
        Outline outline = panel.AddComponent<Outline>();
        outline.effectColor = new Color(0.38f, 0.31f, 0.16f, 0.48f);
        outline.effectDistance = new Vector2(1f, -1f);
        outline.useGraphicAlpha = true;
    }

    private static GameObject CreateTopGroup(Transform parent, string name, float width, Color color)
    {
        GameObject group = Panel(parent, name, color);
        LayoutElement size = group.AddComponent<LayoutElement>();
        size.preferredWidth = width;
        size.preferredHeight = 46f;
        HorizontalLayoutGroup layout = group.AddComponent<HorizontalLayoutGroup>();
        layout.padding = new RectOffset(8, 8, 2, 2);
        layout.spacing = 5f;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childAlignment = TextAnchor.MiddleCenter;
        return group;
    }

    private static RectTransform CreateScrollContent(Transform parent, string name, out GameObject scrollRoot)
    {
        scrollRoot = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(ScrollRect), typeof(LayoutElement));
        scrollRoot.transform.SetParent(parent, false);
        scrollRoot.GetComponent<Image>().color = new Color(0.018f, 0.040f, 0.032f, 0.55f);
        scrollRoot.GetComponent<LayoutElement>().flexibleHeight = 1f;
        GameObject viewport = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
        viewport.transform.SetParent(scrollRoot.transform, false);
        viewport.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.001f);
        Stretch(viewport.GetComponent<RectTransform>());
        GameObject content = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        content.transform.SetParent(viewport.transform, false);
        RectTransform contentRect = content.GetComponent<RectTransform>();
        contentRect.anchorMin = new Vector2(0f, 1f); contentRect.anchorMax = Vector2.one;
        contentRect.pivot = new Vector2(0.5f, 1f); contentRect.offsetMin = contentRect.offsetMax = Vector2.zero;
        VerticalLayoutGroup layout = content.GetComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(6, 6, 6, 6);
        layout.spacing = 6f;
        layout.childControlWidth = true;
        layout.childForceExpandWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandHeight = false;
        content.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        ScrollRect scroll = scrollRoot.GetComponent<ScrollRect>();
        scroll.viewport = viewport.GetComponent<RectTransform>();
        scroll.content = contentRect;
        scroll.horizontal = false;
        return contentRect;
    }

    private static Button NavigationButton(Transform parent, string label, TMP_FontAsset font)
    {
        Button button = CreateButton(parent, label, font);
        LayoutElement element = button.GetComponent<LayoutElement>();
        element.preferredHeight = 52f;
        element.minHeight = 52f;
        return button;
    }

    private static Button CreateTabButton(Transform parent, string label, TMP_FontAsset font)
    {
        Button button = CreateButton(parent, label, font);
        ConfigureCompactTabButton(button);
        return button;
    }

    private static void ConfigureCompactTabBar(GameObject root)
    {
        HorizontalLayoutGroup layout = root.GetComponent<HorizontalLayoutGroup>() ??
                                       root.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = UIComponentStyles.CompactTabSpacing;
        layout.childAlignment = TextAnchor.MiddleLeft;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;
        LayoutElement size = root.GetComponent<LayoutElement>() ?? root.AddComponent<LayoutElement>();
        size.minHeight = UIComponentStyles.CompactTabBarHeight;
        size.preferredHeight = UIComponentStyles.CompactTabBarHeight;
        size.flexibleHeight = 0f;
    }

    private static void ConfigureCompactTabButton(Button button)
    {
        LayoutElement size = button.GetComponent<LayoutElement>();
        size.minWidth = UIComponentStyles.CompactTabButtonWidth;
        size.preferredWidth = UIComponentStyles.CompactTabButtonWidth;
        size.flexibleWidth = 0f;
        size.minHeight = UIComponentStyles.CompactTabBarHeight;
        size.preferredHeight = UIComponentStyles.CompactTabBarHeight;
        size.flexibleHeight = 0f;
    }

    private static void ConfigureCompactActionButton(Button button, float width)
    {
        LayoutElement size = button.GetComponent<LayoutElement>();
        size.minWidth = width;
        size.preferredWidth = width;
        size.flexibleWidth = 0f;
        size.minHeight = UIComponentStyles.CompactControlHeight;
        size.preferredHeight = UIComponentStyles.CompactControlHeight;
        size.flexibleHeight = 0f;
    }

    private static TMP_InputField CreateInputField(Transform parent, string placeholderValue, TMP_FontAsset font)
    {
        GameObject root = new GameObject("TemplateNameInput", typeof(RectTransform), typeof(Image),
            typeof(TMP_InputField), typeof(LayoutElement));
        root.transform.SetParent(parent, false);
        root.GetComponent<Image>().color = new Color(0.025f, 0.055f, 0.043f, 1f);
        LayoutElement rootSize = root.GetComponent<LayoutElement>();
        rootSize.minHeight = UIComponentStyles.CompactControlHeight;
        rootSize.preferredHeight = UIComponentStyles.CompactControlHeight;
        rootSize.flexibleHeight = 0f;
        TMP_Text text = CreateText(root.transform, string.Empty, 15f, font, 42f);
        Stretch(text.rectTransform);
        text.rectTransform.offsetMin = new Vector2(10f, 3f);
        text.rectTransform.offsetMax = new Vector2(-10f, -3f);
        text.enableWordWrapping = false;
        text.overflowMode = TextOverflowModes.Ellipsis;
        TMP_Text placeholder = CreateText(root.transform, placeholderValue, 15f, font, 42f);
        Stretch(placeholder.rectTransform);
        placeholder.rectTransform.offsetMin = new Vector2(10f, 3f);
        placeholder.rectTransform.offsetMax = new Vector2(-10f, -3f);
        placeholder.color = new Color(0.46f, 0.52f, 0.45f, 1f);
        placeholder.fontStyle = FontStyles.Italic;
        TMP_InputField input = root.GetComponent<TMP_InputField>();
        input.textViewport = root.GetComponent<RectTransform>();
        input.textComponent = text;
        input.placeholder = placeholder;
        return input;
    }

    private static Button CreateButton(Transform parent, string label, TMP_FontAsset font)
    {
        GameObject go = new GameObject(label.Replace("\n", string.Empty), typeof(RectTransform), typeof(Image),
            typeof(Button), typeof(LayoutElement));
        go.transform.SetParent(parent, false);
        go.GetComponent<Image>().color = new Color(0.075f, 0.125f, 0.095f, 0.98f);
        go.GetComponent<LayoutElement>().preferredHeight = 42f;
        TMP_Text text = CreateText(go.transform, label, 16, font);
        text.alignment = TextAlignmentOptions.Center;
        Stretch(text.rectTransform);
        return go.GetComponent<Button>();
    }

    private static TMP_Text CreateText(Transform parent, string value, float size, TMP_FontAsset font, float height = 36f)
    {
        GameObject go = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI), typeof(LayoutElement));
        go.transform.SetParent(parent, false);
        TMP_Text text = go.GetComponent<TMP_Text>();
        text.font = font;
        text.text = value;
        text.fontSize = size;
        text.color = new Color(0.91f, 0.92f, 0.84f, 1f);
        text.alignment = TextAlignmentOptions.MidlineLeft;
        go.GetComponent<LayoutElement>().preferredHeight = height;
        return text;
    }

    private static GameObject Panel(Transform parent, string name, Color color)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
        if (parent != null) go.transform.SetParent(parent, false);
        go.GetComponent<Image>().color = color;
        Stretch(go.GetComponent<RectTransform>());
        return go;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }
}
#endif
