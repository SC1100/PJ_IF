namespace InterFacer.Core.Abstractions;

public interface IPromptProvider
{
    string LoadPrompt(string relativeOrAbsolutePath);
}
