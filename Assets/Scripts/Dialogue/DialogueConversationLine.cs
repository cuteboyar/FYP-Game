using System;
using UnityEngine;

[Serializable]
public class DialogueConversationLine
{
    [Tooltip("Leave blank to automatically use this NPC's name (e.g. Mayor). Set to 'Player' for player replies.")]
    public string speakerName;

    [TextArea(2, 5)]
    public string text;

    [Tooltip("Optional voice audio clip played when this line appears.")]
    public AudioClip voiceClip;
}
