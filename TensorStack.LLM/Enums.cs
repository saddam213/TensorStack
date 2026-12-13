namespace TensorStack.LLM
{
    public enum LogLevelType
    {
        None = 0,
        Debug = 1,
        Info = 2,
        Warn = 3,
        Error = 4,
        Continue = 5
    }


    public enum PromptTemplate
    {
        Qwen30 = 0,
        Qwen35 = 1,
        Qwen36 = 2,
        Qwen38 = 3,
        Qwen4 = 4,
        Gemma4 = 10,
        Granite42 = 20,
        Nemotron35 = 30,
        LFM3 = 40,
        GptOss = 50,
        MuseGlimmer = 60,
        Inkling2 = 70,
        Mistral4 = 80
    }


    public enum ConversationRole
    {
        User = 0,
        System = 1,
        Assistant = 2,
        Tool = 3
    }
}