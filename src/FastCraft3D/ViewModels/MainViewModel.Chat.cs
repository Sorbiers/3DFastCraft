using FastCraft3D.Chat;
using FastCraft3D.Io;

namespace FastCraft3D.ViewModels;

/// <summary>One who may answer in the chat, as the lists show them.</summary>
public sealed record AiProviderChoice(AiProvider Provider, string Name);

/// <summary>What the AI chat remembers: who answers, with which model. The talk itself is the panel's: see View/ChatPanel.</summary>
public sealed partial class MainViewModel
{
    private string? chatAddress, chatModel, chatOther;
    private AiProvider chatProvider;
    private Dictionary<string, string> chatModels = [];
    private bool isChatOpen;

    // This user's own, so that a test can stand in for them.
    internal AiKeys Keys { get; set; } = AiKeys.OfThisUser;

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

    /// <summary>LM Studio first: it is free, and nothing leaves the computer.</summary>
    public IReadOnlyList<AiProviderChoice> AiProviders { get; } =
    [
        new(AiProvider.LmStudio, "LM Studio, on this computer"),
        new(AiProvider.OpenAi, "OpenAI (ChatGPT)"),
        new(AiProvider.Gemini, "Google Gemini"),
        new(AiProvider.Claude, "Claude"),
        new(AiProvider.Other, "Another address"),
    ];

    public AiProviderChoice SelectedAiProvider
    {
        get => AiProviders.First(p => p.Provider == chatProvider);
        set
        {
            if (value is null || value.Provider == chatProvider) return;
            chatProvider = value.Provider;
            SettingsChanged?.Invoke();
            RaiseAi();
        }
    }

    public AiProvider ChatProvider => chatProvider;

    /// <summary>Who answers, or where, has changed: another list of models, and another to be told what is said.</summary>
    private void RaiseAi()
    {
        Raise(nameof(SelectedAiProvider));
        Raise(nameof(ChatProvider));
        Raise(nameof(ChatModel));
        Raise(nameof(HasChatKey));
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
                if (chatProvider == AiProvider.LmStudio) RaiseAi();
            }
            Raise(nameof(ChatAddress));
        }
    }

    /// <summary>The address of a service of the person's own finding.</summary>
    public string ChatOtherAddress
    {
        get => chatOther ?? "";
        set
        {
            string tidied = HostedAi.Tidied(value);
            if (chatOther != tidied)
            {
                chatOther = tidied;
                SettingsChanged?.Invoke();
                if (chatProvider == AiProvider.Other) RaiseAi();
            }
            Raise(nameof(ChatOtherAddress));
        }
    }

    /// <summary>The model chosen to talk to, each service's own; null in LM Studio for whichever is loaded.</summary>
    public string? ChatModel
    {
        get => chatProvider == AiProvider.LmStudio ? chatModel : chatModels.GetValueOrDefault(ModelsOf);
        set
        {
            if (ChatModel == value) return;
            if (chatProvider == AiProvider.LmStudio) chatModel = value;
            else if (value is null) chatModels.Remove(ModelsOf);
            else chatModels[ModelsOf] = value;
            SettingsChanged?.Invoke();
            Raise(nameof(ChatModel));
        }
    }

    /// <summary>
    /// What the key and the model are kept under. With the address for a service of the person's own
    /// finding, or a key given for one would be sent to the next address typed in.
    /// </summary>
    private string ModelsOf => chatProvider == AiProvider.Other ? $"Other {ChatOtherAddress}" : chatProvider.ToString();

    public bool HasChatKey => chatProvider != AiProvider.LmStudio && Keys.Has(ModelsOf);

    /// <param name="key">Null forgets it.</param>
    public void KeepChatKey(string? key)
    {
        if (chatProvider == AiProvider.LmStudio) return;
        Keys.Keep(ModelsOf, key);
        RaiseAi();
    }

    /// <summary>Whoever answers in the chat, to be asked once and let go of.</summary>
    internal AiServer ConnectAi() => chatProvider switch
    {
        AiProvider.OpenAi => HostedAi.OpenAi(Keys.Find(ModelsOf)),
        AiProvider.Gemini => HostedAi.Gemini(Keys.Find(ModelsOf)),
        AiProvider.Claude => new ClaudeAi(Keys.Find(ModelsOf)),
        AiProvider.Other => HostedAi.Other(ChatOtherAddress, Keys.Find(ModelsOf)),
        _ => new LmStudio(ChatAddress),
    };
}
