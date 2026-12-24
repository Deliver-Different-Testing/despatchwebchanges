import {describe, expect, it} from 'vitest';
import {chainFromJobs} from './buildChain';
import {extrasFromApi, type ChainJobExtrasDto} from './extrasFromApi';
import {createMockJob} from '../../__testUtils__/mockJob';

const dto = (over: Partial<ChainJobExtrasDto> = {}): ChainJobExtrasDto => ({
    jobId: 2, tote: null, automations: [], automationFailures: 0, workflowStepsDone: 0, notificationsSent: 0, ...over,
});

describe('extrasFromApi', () => {
    it('gives no badges for a leg with nothing to show', () => {
        expect(extrasFromApi([dto()]).legs['2']?.badges).toEqual([]);
    });

    it('turns steps, automations and notifications into badges', () => {
        const badges = extrasFromApi([dto({workflowStepsDone: 3, automations: ['Notify depot'], notificationsSent: 1})]).legs['2']?.badges ?? [];
        expect(badges.map(b => b.kind)).toEqual(['workflow', 'automation', 'notification']);
        expect(badges[0]?.label).toBe('3 driver steps completed');
        expect(badges[2]?.label).toBe('1 notification sent');
    });

    it('marks automations failed when any run failed', () => {
        const badge = extrasFromApi([dto({automations: ['A'], automationFailures: 2})]).legs['2']?.badges[0];
        expect(badge?.state).toBe('failed');
        expect(badge?.label).toBe('2 automation runs failed');
    });

    it('maps totes onto the leg', () => {
        const tote = extrasFromApi([dto({tote: {totes: 2, items: 5, labels: ['T-1', 'T-2']}})]).legs['2']?.tote;
        expect(tote).toMatchObject({totes: 2, items: 5, toteLabels: ['T-1', 'T-2']});
    });

    it('reaches the chain leg for that job id', () => {
        const jobs = [createMockJob({id: 1, jobNo: 'KT1'}), createMockJob({id: 2, jobNo: 'KT1LHP'}), createMockJob({id: 3, jobNo: 'KT1DEL'})];
        const model = chainFromJobs(jobs, extrasFromApi([dto({tote: {totes: 1, items: 2, labels: []}})]));
        expect(model.legs[0]?.tote?.items).toBe(2);
        expect(model.legs[1]?.tote).toBeUndefined();
    });
});
