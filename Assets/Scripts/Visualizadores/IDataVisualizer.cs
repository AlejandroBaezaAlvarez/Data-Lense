using System;

/// <summary>
/// The slice of a visualizer that Main_Menu drives.
/// <para>
/// Every visualizer lives as a separate MonoBehaviour on the same GameObject, so
/// they share one transform: whatever a visualizer leaves behind stays in front of
/// whichever one runs next. The invariant that keeps that safe is "tear every
/// visualizer down before showing one", and it used to be a hand-written chain of
/// thirteen four-line blocks in ClearAllVisualizers plus the same thirteen
/// assignments again in Awake. Adding a visualizer and forgetting either place
/// produced exactly the corruption the chain exists to prevent, with no compiler
/// help and no runtime error.
/// </para>
/// <para>
/// With this interface Main_Menu discovers the visualizers instead of listing
/// them, so a new one is wired up by implementing it and nothing else.
/// </para>
/// </summary>
public interface IDataVisualizer
{
    /// <summary>True while this is the visualizer the user is looking at.</summary>
    bool IsActiveViz { get; set; }

    /// <summary>Invoked when the user backs out of this visualizer's prompt.</summary>
    Action OnCancel { get; set; }

    /// <summary>Closes the column prompt, if this visualizer has one open.</summary>
    void ClosePrompt();

    /// <summary>Destroys everything this visualizer spawned.</summary>
    void Clear();

    /// <summary>Forgets the columns the user picked, so the next prompt starts clean.</summary>
    void ResetSelection();
}
