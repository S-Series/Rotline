using UnityEngine;
using UnityEngine.UI;

// Optional information line saved on the oval expedition's run canvas.
public sealed class ExpeditionMechanicHud : MonoBehaviour
{
    [SerializeField] private Text label;
    [SerializeField] private SurvivalRunController survival;
    [SerializeField] private ExpeditionVolcano volcano;
    [SerializeField] private ExpeditionMaze maze;
    [SerializeField] private ExpeditionFlood flood;
    [SerializeField] private ExpeditionColony colony;

    private float refreshAt;

    private void Update()
    {
        if (Time.unscaledTime < refreshAt) return;
        refreshAt = Time.unscaledTime + .15f;
        if (label == null) return;

        var run = survival != null ? survival.Expedition : null;
        if (run == null || !run.IsActivePlay)
        {
            label.enabled = false;
            return;
        }

        Vector2 position = survival.Player.transform.position;
        string message = string.Empty;
        bool inMaze = run.Map.TryLocateNest(position, out var nest) && nest == ExpeditionNestId.Maze;
        switch (nest)
        {
            case ExpeditionNestId.Volcano: message = VolcanoStatus(run); break;
            case ExpeditionNestId.Flood: message = FloodStatus(run, position); break;
            case ExpeditionNestId.Colony: message = ColonyStatus(run); break;
        }
        if (maze != null && maze.IsBound && (inMaze && run.IsCoreAlive(ExpeditionNestId.Maze) || maze.Stacks > 0))
        {
            int increase = Mathf.RoundToInt((maze.IncomingDamageMultiplier - 1) * 100);
            string progress = maze.IsAccumulating ? (maze.Stacks == maze.MaximumStacks ? " · 최대" : " · 누적 중") : " · 감소 중";
            string mazeStatus = $"미로 · {maze.Stacks}/{maze.MaximumStacks}중첩 · 받는 피해 +{increase}%{progress}";
            message = message.Length > 0 ? message + "\n" + mazeStatus : mazeStatus;
        }

        if (label.text != message) label.text = message;
        label.enabled = message.Length > 0;
    }

    private string VolcanoStatus(ExpeditionRun run)
    {
        if (volcano == null || !volcano.IsBound) return string.Empty;
        if (!run.IsCoreAlive(ExpeditionNestId.Volcano)) return "화산 · 운석 낙하 종료";
        return volcano.Phase switch
        {
            ExpeditionMeteorPhase.Warning => "화산 · 운석 예고 · 원 밖으로 피하세요",
            ExpeditionMeteorPhase.Falling => "화산 · 운석 낙하 중",
            ExpeditionMeteorPhase.Impact => "화산 · 운석 충돌",
            _ => "화산 · 다음 운석 대기"
        };
    }

    private string FloodStatus(ExpeditionRun run, Vector2 position)
    {
        if (flood == null || !flood.IsBound) return string.Empty;
        if (!run.IsCoreAlive(ExpeditionNestId.Flood)) return "범람 · 수로 범람 종료";
        if (flood.IsFloodProtected(position)) return "범람 · 이 칸은 정화 보호 중";
        return flood.Phase switch
        {
            ExpeditionFloodPhase.Warning => "범람 · 범람 예고 · 마른 우회로 이용",
            ExpeditionFloodPhase.Flooded => "범람 · 수로에 오염 확산 중 · 마른 우회로 이용",
            _ => "범람 · 수로 안정"
        };
    }

    private string ColonyStatus(ExpeditionRun run)
    {
        if (colony == null || !colony.IsBound) return string.Empty;
        if (!run.IsCoreAlive(ExpeditionNestId.Colony)) return "군체 · 기관 지원 종료";
        int live = 0;
        if (colony.GetOrgan(ExpeditionColonyRole.Healing)?.IsLive == true) live++;
        if (colony.GetOrgan(ExpeditionColonyRole.Movement)?.IsLive == true) live++;
        if (colony.GetOrgan(ExpeditionColonyRole.Ranged)?.IsLive == true) live++;
        return $"군체 · 생존 지원기관 {live}/3";
    }
}
