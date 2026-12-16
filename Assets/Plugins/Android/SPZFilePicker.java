package com.spzruntimeviewer;

import android.app.Activity;
import android.content.Intent;

import com.unity3d.player.UnityPlayer;

public final class SPZFilePicker {
    private SPZFilePicker() {}

    public static void open(String unityGameObjectName) {
        Activity activity = UnityPlayer.currentActivity;
        Intent intent = new Intent(activity, SPZFilePickerActivity.class);
        intent.putExtra(SPZFilePickerActivity.EXTRA_UNITY_OBJECT, unityGameObjectName);
        activity.startActivity(intent);
    }
}
