using System;
using FlutterUnityIntegration;
using UnityEngine;

/// <summary>
/// An example of a game that Flutter controls and shows the score of. Change it to fit your game.
///
/// In Flutter:
/// controller.callMethod('GameState', 'start', 1);
/// controller.callMethod('GameState', 'setPaused', true);
///
/// Every change arrives in onUnityEvent as 'state', with only the fields that are different.
/// </summary>
public class GameState : FlutterBehaviour
{
    // Use fields for this. Unity can strip properties that only the json code reads from a release build,
    // unless you add [Preserve] to each of them.
    public class State
    {
        public bool isPlaying;
        public bool isPaused;
        public int level;
        public int score;
    }

    private readonly State _state = new State();

    protected override string FlutterName => "GameState";

    [FlutterMethod("start")]
    public void StartGame(int level)
    {
        SetPaused(false);
        Change(state =>
        {
            state.isPlaying = true;
            state.level = level;
            state.score = 0;
        });
    }

    [FlutterMethod("stop")]
    public void StopGame()
    {
        SetPaused(false);
        Change(state => state.isPlaying = false);
        SendToFlutter("gameOver", _state);
    }

    /// <summary>
    /// Unity keeps drawing, so a pause menu in Unity still works.
    /// Add 'AudioListener.pause = isPaused;' when your game has sound.
    /// </summary>
    [FlutterMethod("setPaused")]
    public void SetPaused(bool isPaused)
    {
        Time.timeScale = isPaused ? 0 : 1;
        Change(state => state.isPaused = isPaused);
    }

    [FlutterMethod("addScore")]
    public void AddScore(int points)
    {
        Change(state => state.score += points);
    }

    /// <summary>For a new UnityWidget that doesn't know the state yet.</summary>
    [FlutterMethod("getState")]
    public void SendState()
    {
        ResetChangesToFlutter("state");
        SendChangesToFlutter("state", _state);
    }

    private void Change(Action<State> change)
    {
        change(_state);
        SendChangesToFlutter("state", _state);
    }
}
