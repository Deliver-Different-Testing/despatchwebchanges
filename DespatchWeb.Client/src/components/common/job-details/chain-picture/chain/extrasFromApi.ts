import type {ChainBadge, ChainExtras, ToteLoad} from './chainModel';

export interface ChainJobExtrasDto {
    jobId: number;
    tote: {totes: number; items: number; labels: string[]} | null;
    automations: string[];
    automationFailures: number;
    workflowStepsDone: number;
    notificationsSent: number;
}

const plural = (n: number, one: string, many: string) => `${n} ${n === 1 ? one : many}`;

function badgesOf(dto: ChainJobExtrasDto): ChainBadge[] {
    const badges: ChainBadge[] = [];
    if (dto.workflowStepsDone > 0) {
        badges.push({
            kind: 'workflow', state: 'done', count: dto.workflowStepsDone,
            label: `${plural(dto.workflowStepsDone, 'driver step', 'driver steps')} completed`, detail: [],
        });
    }
    if (dto.automations.length > 0) {
        badges.push({
            kind: 'automation', state: dto.automationFailures > 0 ? 'failed' : 'done', count: dto.automations.length,
            label: dto.automationFailures > 0 ? `${plural(dto.automationFailures, 'automation run', 'automation runs')} failed` : 'Automations ran',
            detail: dto.automations,
        });
    }
    if (dto.notificationsSent > 0) {
        badges.push({
            kind: 'notification', state: 'done', count: dto.notificationsSent,
            label: `${plural(dto.notificationsSent, 'notification', 'notifications')} sent`, detail: [],
        });
    }
    return badges;
}

function toteOf(dto: ChainJobExtrasDto): ToteLoad | undefined {
    if (!dto.tote) return undefined;
    return {action: 'carried', totes: dto.tote.totes, items: dto.tote.items, toteLabels: dto.tote.labels};
}

export function extrasFromApi(dtos: ChainJobExtrasDto[]): ChainExtras {
    const legs: ChainExtras['legs'] = {};
    for (const dto of dtos) legs[String(dto.jobId)] = {badges: badgesOf(dto), tote: toteOf(dto)};
    return {itemsLabel: '', itemCount: 0, legs, stops: {}};
}
