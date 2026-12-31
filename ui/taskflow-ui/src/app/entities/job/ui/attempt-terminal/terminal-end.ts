const CLOSE_REASONS = {
  'shell-exited': $localize`:@@attemptTerminal.end.shellExited:Shell завершён.`,
  'attempt-finished': $localize`:@@attemptTerminal.end.attemptFinished:Попытка закончилась или её песочница удалена, терминал закрыт.`,
  'client-closed': $localize`:@@attemptTerminal.end.clientClosed:Терминал закрыт.`,
  'limit-reached': $localize`:@@attemptTerminal.end.limitReached:У попытки уже открыто наибольшее число терминалов. Закройте один из них.`,
  'invalid-message': $localize`:@@attemptTerminal.end.invalidMessage:Сервер не понял сообщение терминала. Обновите страницу.`,
  'no-answer': $localize`:@@attemptTerminal.end.noAnswer:Воркер не ответил: песочницы уже нет или терминал на воркере выключен.`,
  'worker-lost': $localize`:@@attemptTerminal.end.workerLost:Связь с воркером потеряна.`,
  failed: $localize`:@@attemptTerminal.end.failed:Терминал закрылся из-за ошибки.`,
  'coordinator-stopping': $localize`:@@attemptTerminal.end.stopping:Сервер перезапускается, терминал закрыт.`,
} as const;

export const TERMINAL_END_MESSAGES = {
  ...CLOSE_REASONS,
  refused: $localize`:@@attemptTerminal.end.refused:Сервер не открыл терминал: песочницы job-а уже нет, терминал выключен или адрес страницы не разрешён.`,
  disconnected: $localize`:@@attemptTerminal.end.disconnected:Соединение с сервером прервалось.`,
} as const;

export type TerminalEnd = keyof typeof TERMINAL_END_MESSAGES;

const EXPECTED_ENDS: readonly TerminalEnd[] = ['shell-exited', 'attempt-finished', 'client-closed'];

function isCloseReason(reason: string): reason is keyof typeof CLOSE_REASONS {
  return Object.hasOwn(CLOSE_REASONS, reason);
}

export function terminalEnd(accepted: boolean, reason: string): TerminalEnd {
  if (!accepted) {
    return 'refused';
  }
  if (reason === '') {
    return 'disconnected';
  }
  return isCloseReason(reason) ? reason : 'failed';
}

export function isProblem(end: TerminalEnd): boolean {
  return !EXPECTED_ENDS.includes(end);
}
