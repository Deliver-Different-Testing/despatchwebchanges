/** @vitest-environment node */
import type {Mocked} from 'vitest';
import {bookReturn, getReturnDraft, returnJobApi} from './returnJobApi';
import {apiClient} from './client';

vi.mock('./client', () => ({apiClient: {get: vi.fn(), post: vi.fn()}}));

const mockApiClient = apiClient as Mocked<typeof apiClient>;

describe('returnJobApi', () => {
    it('reads the draft from the job\'s return-draft endpoint', async () => {
        mockApiClient.get.mockResolvedValue({jobId: 5});

        const draft = await getReturnDraft(5, {signal: undefined});

        expect(mockApiClient.get).toHaveBeenCalledWith('/api/jobs/5/return-draft', undefined, {signal: undefined});
        expect(draft).toEqual({jobId: 5});
    });

    it('books the return with the dispatcher\'s overrides', async () => {
        mockApiClient.post.mockResolvedValue({jobId: 9, jobNumber: 'E9', amount: 12, rateFailed: false});

        const result = await bookReturn(5, {speedId: 2, idempotencyKey: 'k1'});

        expect(mockApiClient.post).toHaveBeenCalledWith('/api/jobs/5/return', {speedId: 2, idempotencyKey: 'k1'});
        expect(result.jobNumber).toBe('E9');
    });

    it('exposes both calls on the namespace object', () => {
        expect(returnJobApi.bookReturn).toBe(bookReturn);
        expect(returnJobApi.getReturnDraft).toBe(getReturnDraft);
    });
});
