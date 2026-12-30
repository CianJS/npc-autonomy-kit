using Newtonsoft.Json;
using System;
using UnityEngine;
using static UnityEngine.Mathf;
using V = UnityEngine.Vector3;
using T = UnityEngine.Transform;

public partial class Demo
{
    DialogueTiming timing;
    Sheet menu;
    TextMesh[] fields;
    bool settingsOpen, lastTime, lastOpen, lastIndicator;
    void setupSettings()
    {
        timing = gameObject.AddComponent<DialogueTiming>();
        string option = arg("-responseTime");
        if (option != "" && option != "on" && option != "off") throw new ArgumentException("Use -responseTime on or off.");
        if (autoplay || option != "") timing.SetForSession(option == "on");
        if (autoplay) timing.Display.ShowModelIndicator = true;
    }
    void buildPreferences()
    {
        menu = art(49);
        fields = new[]{
            type(28,252,"대화 설정",15,0xffd488,TextAnchor.MiddleLeft,50),
            type(233,253,"F1   닫기",13,0xbecee1,TextAnchor.MiddleRight,50),
            type(28,287,"Local AI 표시",17,0xffffff,TextAnchor.MiddleLeft,50),
            type(162,288,"I",14,0xbdd5ee,TextAnchor.MiddleCenter,50),
            type(28,322,"응답 시간 표시",17,0xffffff,TextAnchor.MiddleLeft,50),
            type(162,323,"T",14,0xbdd5ee,TextAnchor.MiddleCenter,50)
        };
        lastOpen = !settingsOpen;
    }
    void setTiming(bool enabled)
    {
        if (autoplay) timing.SetForSession(enabled); else timing.ShowResponseTime = enabled;
    }
    void toggleIndicator()
    {
        bool enabled = !timing.ShowModelIndicator;
        if (autoplay) timing.Display.ShowModelIndicator = enabled;
        else timing.ShowModelIndicator = enabled;
    }
    void readSettings()
    {
        if (settingsOpen && Input.GetMouseButtonDown(0))
        {
            Vector3 pt = cam.ScreenToViewportPoint(Input.mousePosition);
            float x = pt.x * 640, y = (1 - pt.y) * 360;
            if (x >= 12 && x <= 250 && y >= 270 && y < 345) press(y < 305 ? KeyCode.I : KeyCode.T);
            else press(KeyCode.F1);
        }
    }
    void drawSettings()
    {
        bool on = timing.ShowResponseTime, indicator = timing.ShowModelIndicator;
        if (lastOpen == settingsOpen && lastTime == on && lastIndicator == indicator) return;
        lastOpen = settingsOpen; lastTime = on; lastIndicator = indicator;
        show(menu.root, settingsOpen);
        foreach (var l in fields) show(l.transform, settingsOpen);
        if (settingsOpen)
        {
            menu.begin();
            menu.pill(12, 234, 238, 112, 10, 0x7893b2);
            menu.pill(13, 235, 236, 110, 9, 0x131e31);
            menu.rect(24, 270, 213, 1, 0x405067);
            drawToggle(288, indicator);
            drawToggle(323, on);
            menu.apply();
        }
        if (autoplay) Debug.Log("PREFERENCE " + JsonConvert.SerializeObject(new { game, frame = step, settingsOpen, indicator, on }));
    }
    void drawToggle(int y, bool enabled)
    {
        menu.pill(151, y - 11, 22, 22, 4, 0x334257);
        menu.pill(184, y - 11, 48, 23, 11, enabled ? 0x28ae84 : 0x58697e);
        menu.circle(enabled ? 220 : 196, y + .5f, 8.5f, 0xffffff);
    }
    void fitWindow()
    {
        float ratio = (float)Screen.width / Screen.height / (640f / 360);
        cam.rect = ratio > 1 ? new Rect(.5f - .5f / ratio, 0, 1 / ratio, 1) : new Rect(0, (1 - ratio) * .5f, 1, ratio);
    }
}
