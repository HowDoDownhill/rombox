using Godot;

// The small round badge in a poster's corner: a tick for a game you can play, a clock while a
// request waits or is being found, a cross when it was turned down or cancelled.
public partial class RequestStatusDot : Control
{
    private RequestState state;

    public RequestStatusDot(float size)
    {
        CustomMinimumSize = new Vector2(size, size);
        Size = CustomMinimumSize;
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public RequestStatusDot()
    {
    }

    public RequestState State
    {
        get => state;
        set
        {
            state = value;
            Visible = value != RequestState.None;
            QueueRedraw();
        }
    }

    public override void _Draw()
    {
        if (state == RequestState.None)
        {
            return;
        }

        Color color = RequestStatus.ColorOf(state);
        float radius = Size.X / 2.0f;
        Vector2 centre = Size / 2.0f;
        DrawCircle(centre + new Vector2(0, 2), radius, new Color(0, 0, 0, 0.35f), true, -1, true);
        DrawCircle(centre, radius, new Color(color, 0.85f), true, -1, true);
        DrawCircle(centre, radius - 1, color.Lightened(0.3f), false, 2.0f, true);

        float line = Mathf.Max(2.0f, Size.X / 12.0f);
        float unit = radius * 0.5f;
        Color mark = Colors.White;

        switch (state)
        {
            case RequestState.InLibrary:
            case RequestState.Added:
                DrawPolyline(new[] { centre + new Vector2(-unit, 0), centre + new Vector2(-unit * 0.25f, unit * 0.75f), centre + new Vector2(unit, -unit * 0.7f) }, mark, line, true);
                break;
            case RequestState.Waiting:
            case RequestState.Approved:
                DrawArc(centre, unit * 1.15f, 0, Mathf.Tau, 24, mark, line * 0.8f, true);
                DrawLine(centre, centre + new Vector2(0, -unit * 0.8f), mark, line * 0.8f, true);
                DrawLine(centre, centre + new Vector2(unit * 0.6f, 0), mark, line * 0.8f, true);
                break;
            default:
                DrawLine(centre + new Vector2(-unit * 0.7f, -unit * 0.7f), centre + new Vector2(unit * 0.7f, unit * 0.7f), mark, line, true);
                DrawLine(centre + new Vector2(unit * 0.7f, -unit * 0.7f), centre + new Vector2(-unit * 0.7f, unit * 0.7f), mark, line, true);
                break;
        }
    }
}
