namespace BoscaliSummer.Features.World.Domain;

// The pot of curry on the galley's stove: onions, spices, what one has brought, time, and a table to call. Too long and it burns.
internal sealed class ClauseNineGalley
{
    internal enum Stage { Empty, Onions, Spiced, Simmering, Ready, Burnt, Served }

    internal const float OnionSeconds = 9f, SimmerSeconds = 35f, ReadySeconds = 75f, ServedSeconds = 90f;
    private float inStage;

    internal bool Lit { get; private set; }
    internal Stage Now { get; private set; }
    internal int Tomatoes { get; private set; }
    internal int Fish { get; private set; }

    internal void Light() => Lit = !Lit;

    internal bool Hissing => Lit && Now is Stage.Onions or Stage.Spiced or Stage.Simmering;

    internal void Step(float dt)
    {
        if (Now == Stage.Empty || (Now != Stage.Served && !Lit)) return;
        inStage += dt;
        if (Now == Stage.Onions && inStage > OnionSeconds * 4f) Go(Stage.Burnt);
        else if (Now == Stage.Simmering && inStage > SimmerSeconds) Go(Stage.Ready);
        else if (Now == Stage.Ready && inStage > ReadySeconds) Go(Stage.Burnt);
        else if (Now == Stage.Served && inStage > ServedSeconds) Clear();
    }

    // What the spoon in the pot offers now; null while it needs only time.
    internal string Next(int tomatoes, int fish) => !Lit
        ? Now is Stage.Ready ? "CALL EVERYBODY TO THE TABLE" : Now == Stage.Burnt ? "SCRAPE THE POT" : Now == Stage.Served ? null : "LIGHT THE STOVE FIRST"
        : Now switch
        {
            Stage.Empty => "PUT THE ONIONS IN",
            Stage.Onions => inStage < OnionSeconds ? "STIR THE ONIONS" : "ADD THE SPICES",
            Stage.Spiced => tomatoes > 0 ? "ADD YOUR TOMATOES" : fish > 0 ? "ADD YOUR FISH" : "ADD THE STOCK AND WAIT",
            Stage.Simmering => "STIR",
            Stage.Ready => "CALL EVERYBODY TO THE TABLE",
            Stage.Burnt => "SCRAPE THE POT",
            _ => null,
        };

    // Does what Next says; tomatoes and fish are what the cook has in their pockets, and what they still have afterwards.
    internal void Work(ref int tomatoes, ref int fish)
    {
        if (Now == Stage.Burnt) Clear();
        else if (Now == Stage.Ready) Go(Stage.Served);
        else if (!Lit) return;
        else if (Now == Stage.Empty) Go(Stage.Onions);
        else if (Now == Stage.Onions && inStage >= OnionSeconds) Go(Stage.Spiced);
        else if (Now == Stage.Spiced)
        {
            if (tomatoes > 0) (Tomatoes, tomatoes) = (tomatoes, 0);
            else if (fish > 0) (Fish, fish) = (fish, 0);
            else Go(Stage.Simmering);
        }
    }

    internal string Verdict => Tomatoes > 0 && Fish > 0 ? "FISH CURRY WITH TOMATOES FROM ABOARD\nNobody says anything for four minutes.\nThen GRAVEL asks who taught you that. LEDGER takes seconds and does not write it down."
        : Fish > 0 ? "FISH CURRY\nWIDOW nods once. From WIDOW that is a speech."
        : Tomatoes > 0 ? "CURRY WITH REAL TOMATOES\nTIFA TOWER says it tastes like a place. Nobody asks which."
        : "CURRY\nIt is hot, there is a lot of it, and PICKLE has eaten worse this week.";

    private void Go(Stage stage)
    {
        Now = stage;
        inStage = 0f;
    }

    private void Clear()
    {
        Go(Stage.Empty);
        Tomatoes = Fish = 0;
    }
}
