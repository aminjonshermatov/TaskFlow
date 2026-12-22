export function formatDuration(milliseconds: number): string {
  const total = Math.max(0, Math.floor(milliseconds / 1_000));
  const hours = Math.floor(total / 3_600);
  const minutes = Math.floor((total % 3_600) / 60);
  const seconds = total % 60;
  if (hours > 0) {
    return $localize`:@@duration.hoursMinutes:${hours}:hours: ч ${minutes}:minutes: мин`;
  }
  if (minutes > 0) {
    return $localize`:@@duration.minutesSeconds:${minutes}:minutes: мин ${seconds}:seconds: с`;
  }
  return $localize`:@@duration.seconds:${seconds}:seconds: с`;
}
