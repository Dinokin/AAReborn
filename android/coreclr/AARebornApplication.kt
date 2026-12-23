package com.godot.game.app

import android.content.res.AssetManager

class AARebornApplication : GodotApplication() {
    override fun onCreate() {
        super.onCreate()
        System.loadLibrary("AAReborn")
        setAssets(assets)
    }

    private external fun setAssets(assets: AssetManager)
}
