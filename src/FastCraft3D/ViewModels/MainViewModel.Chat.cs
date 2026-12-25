using FastCraft3D.Chat;

namespace FastCraft3D.ViewModels;

/// <summary>What the AI chat remembers. The talk itself is the panel's: see View/ChatPanel.</summary>
public sealed partial class MainViewModel
{
    private string? chatAddress, chatModel;
    private bool isChatOpen;

    /// <summary>Whether the chat stands beside the side panel.</summary>
    public bool IsChatOpen
    {
        get => isChatOpen;
        set
        {
            if (isChatOpen == value) return;
            isChatOpen = value;
            Raise(nameof(IsChatOpen));
        }
    }

    /// <summary>Where LM Studio answers.</summary>
    public string ChatAddress
    {
        get => LmStudio.Tidied(chatAddress);
        set
        {
            string tidied = LmStudio.Tidied(value);
            // The usual address is kept as none, so it can change with LM Studio's own.
            string? kept = tidied == LmStudio.DefaultAddress ? null : tidied;
            if (chatAddress != kept)
            {
                chatAddress = kept;
                SettingsChanged?.Invoke();
            }
            Raise(nameof(ChatAddress));
        }
    }

    /// <summary>The model chosen to talk to, by LM Studio's key; null for whichever is loaded.</summary>
    public string? ChatModel
    {
        get => chatModel;
        set
        {
            if (chatModel == value) return;
            chatModel = value;
            SettingsChanged?.Invoke();
            Raise(nameof(ChatModel));
        }
    }
}
