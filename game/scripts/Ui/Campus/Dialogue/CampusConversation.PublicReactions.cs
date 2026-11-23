using AAReborn.Characters.Rendering;
using Godot;
using AAReborn.Characters;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    private const int PublicSlapReplyRow = 422;
    private const double PublicSlapCompletionDelaySeconds = 10;
    private bool _publicSlap;
    private CampusManualSlap? _manualSlap;
    private double _publicSlapElapsed;
    internal bool PublicSlapCompleted
    {
        get
        {
            return _manualSlap?.Completed == true;
        }
    }

    internal void ConfigurePublicSlap()
    {
        _publicSlap = true;
        _session.Action = (int)CampusAction.PublicSlap;
    }

    private bool StartPublicSlap()
    {
        if (!_publicSlap)
        {
            return false;
        }

        _manualSlap = _social.BeginManualPublicSlap(_session.Partner, _details.PlayerSeat);
        if (_manualSlap is null)
        {
            Closed?.Invoke();

            return true;
        }
        //460CF0:83+153h selects the original one-shot row422. It has no menu.
        var lines = _dialogue.Interruption(_session.Partner, PublicSlapReplyRow);
        CharacterPreview slapReplyPreview = _preview;
        CharacterRenderCard slapInitiatorCard = GameplayCard(slapReplyPreview, _session.Partner);
        int? slapReplyClip = lines.FirstOrDefault().Clip;
        slapReplyPreview.Display(slapInitiatorCard,
            conversationClip: slapReplyClip);
        BeginLines(Phase.PublicReactionReply, lines);

        return true;
    }

    private bool TickPublicSlap(double delta)
    {
        if (!_publicSlap)
        {
            return false;
        }

        if (_manualSlap is null || _manualSlap.Completed)
        {
            return true;
        }

        if (_remaining > 0)
        {
            _remaining -= delta;
            if (_remaining > 0)
            {
                return true;
            }

            if (_lineIndex + 1 < _lines.Length)
            {
                int nextLineIndex = ++_lineIndex;
                DisplayLine(nextLineIndex);

                return true;
            }
            delta = -_remaining;
            _remaining = 0;
        }
        //459D40: ten seconds after the line records finish, still waiting for
        //the voice owner if it is playing. A click may complete sooner.
        _publicSlapElapsed += delta;
        if (_publicSlapElapsed >= PublicSlapCompletionDelaySeconds && !_voice.Playing)
        {
            CompletePublicSlap();
        }

        return true;
    }

    private void AdvancePublicSlap()
    {
        if (_voice.Playing)
        {
            return;
        }

        if (_lineIndex + 1 < _lines.Length)
        {
            int nextLineIndex = ++_lineIndex;
            DisplayLine(nextLineIndex);

            return;
        }
        CompletePublicSlap();
    }

    private void CompletePublicSlap()
    {
        if (_manualSlap is null || !_social.CompleteManualPublicSlap(
            _manualSlap,
            CampusSocialState.Draw))
        {
            return;
        }

        _voice.Stop();
        Closed?.Invoke();
    }
}
