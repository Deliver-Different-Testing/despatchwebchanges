import {describe, expect, it} from 'vitest';
import {createMockJob} from '../../__testUtils__/mockJob';
import {JobStatus} from '../../../../../types/enums/job-status.enum';
import type {IJob} from '../../JobDetails.types';
import {chainFromJobs, legKindOfJob} from './buildChain';
import {jobLegCard} from './fieldMaps';

const job = (overrides: Partial<IJob>) => createMockJob(overrides);

describe('legKindOfJob', () => {
    it('reads the leg from the job-number suffix in a family', () => {
        expect(legKindOfJob(job({jobNo: 'J-1LHP'}), false)).toBe('collection');
        expect(legKindOfJob(job({jobNo: 'J-1LH2'}), false)).toBe('linehaul');
        expect(legKindOfJob(job({jobNo: 'J-1DEL'}), false)).toBe('delivery');
    });

    it('is a direct job when it is the only job or has no known suffix', () => {
        expect(legKindOfJob(job({jobNo: 'J-1LHP'}), true)).toBe('direct');
        expect(legKindOfJob(job({jobNo: 'J-1X'}), false)).toBe('direct');
    });

    it('is a partner leg only when an agent is assigned, not when isAgentJob is set', () => {
        expect(legKindOfJob(job({jobNo: 'J-1LH1', isAgentJob: true}), false)).toBe('linehaul');
        expect(legKindOfJob(job({jobNo: 'J-1LH1', isAgentAssigned: true}), false)).toBe('agent');
    });

    it('is a flight when a flight is assigned, whatever the suffix', () => {
        expect(legKindOfJob(job({jobNo: 'J-1LH1', isFlightAssigned: true}), false)).toBe('flight');
    });
});

describe('chainFromJobs', () => {
    const family = [
        job({id: 1, jobNo: 'J-1'}),
        job({id: 2, jobNo: 'J-1LHP'}),
        job({id: 3, jobNo: 'J-1LH1'}),
        job({id: 4, jobNo: 'J-1DEL'}),
    ];

    it('draws parent as the whole shipment and each child job as one leg', () => {
        const model = chainFromJobs(family);
        expect(model.title).toBe('J-1');
        expect(model.legs.map(l => l.kind)).toEqual(['collection', 'linehaul', 'delivery']);
        expect(model.legs.map(l => l.id)).toEqual(['leg-2', 'leg-3', 'leg-4']);
        expect(model.legs.map(l => l.tab)).toEqual(['LHP', 'LH1', 'DEL']);
    });

    it('puts a pickup first, a delivery last and depots between', () => {
        const model = chainFromJobs(family);
        expect(model.stops.map(s => s.kind)).toEqual(['pickup', 'depot', 'depot', 'delivery']);
        expect(model.legs.map(l => [l.fromStopId, l.toStopId])).toEqual([['s0', 's1'], ['s1', 's2'], ['s2', 's3']]);
    });

    it('draws a single job as one direct leg', () => {
        const model = chainFromJobs([job({id: 9, jobNo: 'J-9'})]);
        expect(model.legs).toHaveLength(1);
        expect(model.legs[0]?.kind).toBe('direct');
        expect(model.stops.map(s => s.kind)).toEqual(['pickup', 'delivery']);
    });

    it('returns an empty picture for no jobs', () => {
        const model = chainFromJobs([]);
        expect(model.legs).toEqual([]);
        expect(model.stops).toEqual([]);
    });

    it('marks later legs upcoming until the earlier ones are done', () => {
        const model = chainFromJobs([
            family[0]!,
            job({id: 2, jobNo: 'J-1LHP', resolvedIsComplete: true}),
            job({id: 3, jobNo: 'J-1LH1'}),
            job({id: 4, jobNo: 'J-1DEL'}),
        ]);
        expect(model.legs.map(l => l.status)).toEqual(['done', 'active', 'upcoming']);
    });
});

describe('leg colour follows the header status tone', () => {
    const toneOf = (resolvedStatusId: number) => jobLegCard(job({resolvedStatusId}), 'direct').tone;

    it('is green for completed, blue for in transit, red for void and grey otherwise', () => {
        expect(toneOf(JobStatus.Completed)).toBe('done');
        expect(toneOf(JobStatus.Dispatched)).toBe('dispatched');
        expect(toneOf(JobStatus.OutForDelivery)).toBe('dispatched');
        expect(toneOf(JobStatus.Void)).toBe('void');
        expect(toneOf(JobStatus.New)).toBe('pending');
    });
});
