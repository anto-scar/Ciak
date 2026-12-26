using Ciak.Core;

namespace Ciak.App.ViewModels;

/// <summary>Domanda mostrata sopra la finestra. Il risultato è l'indice del pulsante, -1 se chiusa.</summary>
public sealed class DialogViewModel : Observable
{
    private readonly TaskCompletionSource<int> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public string Title { get; }
    public string Text { get; }
    public IReadOnlyList<DialogButton> Buttons { get; }
    public Task<int> Result => _done.Task;

    /// <summary>Se presenti, la domanda chiede anche a quale ricetta e a quale slot appartiene un file.</summary>
    public IReadOnlyList<Recipe> Recipes { get; init; } = [];
    public bool AsksSlot => Recipes.Count > 0;
    private Recipe? _recipe;
    public Recipe? Recipe { get => _recipe; set { if (Set(ref _recipe, value)) { Raise(nameof(Slots)); Slot = Slots.Count == 1 ? Slots[0] : null; } } }
    public Func<Recipe, IEnumerable<RecipeSlot>> SlotFilter { get; init; } = r => r.Slots;
    public IReadOnlyList<RecipeSlot> Slots => _recipe is null ? [] : [.. SlotFilter(_recipe)];
    private RecipeSlot? _slot;
    public RecipeSlot? Slot { get => _slot; set => Set(ref _slot, value); }

    public DialogViewModel(string title, string text, params string[] buttons)
    {
        Title = title;
        Text = text;
        Buttons = [.. buttons.Select((b, i) => new DialogButton(b, i == 0, i == buttons.Length - 1, new Command(() => _done.TrySetResult(i), () => i != 0 || !AsksSlot || Slot is not null)))];
    }
    public void Close() => _done.TrySetResult(-1);
}

public sealed record DialogButton(string Text, bool IsPrimary, bool IsLast, Command Command);
