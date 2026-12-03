using System;

/// <summary>
/// Represents a single interactive player reply option displayed alongside the RPG Dialogue Box.
/// </summary>
[Serializable]
public class DialogueChoiceOption
{
    public string label;
    public Action onSelected;

    public DialogueChoiceOption() { }

    public DialogueChoiceOption(string label, Action onSelected)
    {
        this.label = label;
        this.onSelected = onSelected;
    }
}
