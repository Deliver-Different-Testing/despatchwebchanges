import type {Mock} from 'vitest';
import {renderHook, waitFor} from '@testing-library/react';
import {apiClient} from '../api/client';
import {clearSessionContext, getSession, type SessionContextDto} from '../api/session';
import {createQueryWrapper, createTestQueryClient} from '../test/utils';
import {useSessionContext} from './useSessionContext';

vi.mock('../api/client', () => ({apiClient: {get: vi.fn()}}));

const dto = {contactId: 5, firstName: 'Jane', currencyCode: 'USD'} as SessionContextDto;

afterEach(() => clearSessionContext());

it('fetches /api/context once, no retry, and publishes it to getSession()', async () => {
    (apiClient.get as Mock).mockResolvedValue(dto);
    const client = createTestQueryClient();
    const {result} = renderHook(() => useSessionContext(), {wrapper: createQueryWrapper(client)});

    await waitFor(() => expect(result.current.isSuccess).toBe(true));

    expect(apiClient.get).toHaveBeenCalledWith('/api/context');
    expect(getSession()).toMatchObject({contactId: 5, firstName: 'Jane'});
    expect(client.getQueryCache().find({queryKey: ['session', 'context']})).toBeDefined();
});

it('does not retry a failure', async () => {
    (apiClient.get as Mock).mockClear().mockRejectedValue({status: 500, message: 'x'});
    const {result} = renderHook(() => useSessionContext(), {wrapper: createQueryWrapper(createTestQueryClient())});

    await waitFor(() => expect(result.current.isError).toBe(true));

    expect(apiClient.get).toHaveBeenCalledTimes(1);
});
