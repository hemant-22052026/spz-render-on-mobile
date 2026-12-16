package com.spzruntimeviewer;

import android.app.Activity;
import android.content.Intent;
import android.database.Cursor;
import android.net.Uri;
import android.os.Bundle;
import android.provider.OpenableColumns;
import android.util.Log;

import com.unity3d.player.UnityPlayer;

import org.json.JSONObject;

import java.io.File;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.util.UUID;

public final class SPZFilePickerActivity extends Activity {
    static final String EXTRA_UNITY_OBJECT = "spz_unity_object";
    private static final int REQUEST_OPEN_DOCUMENT = 7421;
    private static final String TAG = "SPZFilePicker";
    private String unityObjectName;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        unityObjectName = getIntent().getStringExtra(EXTRA_UNITY_OBJECT);

        Intent picker = new Intent(Intent.ACTION_OPEN_DOCUMENT);
        picker.addCategory(Intent.CATEGORY_OPENABLE);
        picker.setType("*/*");
        picker.putExtra(Intent.EXTRA_LOCAL_ONLY, true);
        picker.putExtra(Intent.EXTRA_TITLE, "Select an SPZ file");
        try {
            startActivityForResult(picker, REQUEST_OPEN_DOCUMENT);
        } catch (Exception exception) {
            sendResult(null, null, "Could not open Android's document picker: " + exception.getMessage(), false);
            finish();
        }
    }

    @Override
    protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        super.onActivityResult(requestCode, resultCode, data);
        if (requestCode != REQUEST_OPEN_DOCUMENT)
            return;
        if (resultCode != RESULT_OK || data == null || data.getData() == null) {
            sendResult(null, null, null, true);
            finish();
            return;
        }

        Uri uri = data.getData();
        String displayName = queryDisplayName(uri);
        if (displayName == null || !displayName.toLowerCase(java.util.Locale.ROOT).endsWith(".spz")) {
            sendResult(null, displayName, "Choose a file whose name ends in .spz.", false);
            finish();
            return;
        }

        File stagedFile = new File(getCacheDir(), "spz-picker-" + UUID.randomUUID() + ".spz");
        try (InputStream input = getContentResolver().openInputStream(uri);
             FileOutputStream output = new FileOutputStream(stagedFile)) {
            if (input == null)
                throw new IllegalStateException("Android could not read the selected file.");
            byte[] buffer = new byte[64 * 1024];
            int count;
            while ((count = input.read(buffer)) != -1)
                output.write(buffer, 0, count);
            output.flush();
            sendResult(stagedFile.getAbsolutePath(), displayName, null, false);
        } catch (Exception exception) {
            if (stagedFile.exists())
                stagedFile.delete();
            Log.e(TAG, "Unable to copy the selected SPZ into app cache", exception);
            sendResult(null, displayName, "Could not read the selected file: " + exception.getMessage(), false);
        }
        finish();
    }

    private String queryDisplayName(Uri uri) {
        try (Cursor cursor = getContentResolver().query(uri,
                new String[] { OpenableColumns.DISPLAY_NAME }, null, null, null)) {
            if (cursor != null && cursor.moveToFirst())
                return cursor.getString(0);
        } catch (Exception exception) {
            Log.w(TAG, "Could not read the selected document name", exception);
        }
        String path = uri.getLastPathSegment();
        return path == null ? null : path;
    }

    private void sendResult(String path, String displayName, String error, boolean cancelled) {
        if (unityObjectName == null || unityObjectName.isEmpty())
            return;
        try {
            JSONObject result = new JSONObject();
            result.put("path", path == null ? "" : path);
            result.put("displayName", displayName == null ? "" : displayName);
            result.put("error", error == null ? "" : error);
            result.put("cancelled", cancelled);
            UnityPlayer.UnitySendMessage(unityObjectName, "OnSpzPickerResult", result.toString());
        } catch (Exception exception) {
            Log.e(TAG, "Unable to send picker result to Unity", exception);
        }
    }
}
