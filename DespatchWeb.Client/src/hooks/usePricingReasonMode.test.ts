import {renderHook, waitFor} from '@testing-library/react';
import {getTenantPricingReasonMode} from '../api/tenantSettingsApi';
import {resetPricingReasonMode, usePricingReasonMode} from './usePricingReasonMode';

vi.mock('../api/tenantSettingsApi', () => ({getTenantPricingReasonMode: vi.fn()}));

describe('usePricingReasonMode', () => {
    beforeEach(() => {
        resetPricingReasonMode();
        vi.mocked(getTenantPricingReasonMode).mockReset();
    });

    it('is optional until the setting loads, then follows it', async () => {
        vi.mocked(getTenantPricingReasonMode).mockResolvedValue('required');

        const {result} = renderHook(() => usePricingReasonMode());

        expect(result.current).toBe('optional');
        await waitFor(() => expect(result.current).toBe('required'));
    });

    it('fetches once and shares the answer with later consumers', async () => {
        vi.mocked(getTenantPricingReasonMode).mockResolvedValue('required');

        const first = renderHook(() => usePricingReasonMode());
        await waitFor(() => expect(first.result.current).toBe('required'));
        const second = renderHook(() => usePricingReasonMode());

        expect(second.result.current).toBe('required');
        expect(getTenantPricingReasonMode).toHaveBeenCalledTimes(1);
    });

    it('stays optional, and retries on the next mount, when the read fails', async () => {
        vi.spyOn(console, 'error').mockImplementation(() => {});
        vi.mocked(getTenantPricingReasonMode).mockRejectedValueOnce(new Error('boom'));

        const first = renderHook(() => usePricingReasonMode());
        await waitFor(() => expect(getTenantPricingReasonMode).toHaveBeenCalledTimes(1));
        expect(first.result.current).toBe('optional');

        vi.mocked(getTenantPricingReasonMode).mockResolvedValue('required');
        const second = renderHook(() => usePricingReasonMode());
        await waitFor(() => expect(second.result.current).toBe('required'));
    });
});
