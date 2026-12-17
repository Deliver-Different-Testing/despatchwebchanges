import {describe, expect, it, vi} from 'vitest';
import {screen, waitFor} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {renderWithProviders} from '../../../../test/utils';
import {createMockJob} from '../__testUtils__/mockJob';
import {chainFromJobs} from './chain/buildChain';
import {JobsOnly} from './JobsOnly';

const model = chainFromJobs([
    createMockJob({id: 1, jobNo: 'J-1'}),
    createMockJob({id: 2, jobNo: 'J-1LHP'}),
    createMockJob({id: 3, jobNo: 'J-1LH1'}),
    createMockJob({id: 4, jobNo: 'J-1DEL'}),
]);

const jobButtons = () =>
    screen.getAllByRole('button').filter(b => /Press to open this job/.test(b.getAttribute('aria-label') ?? ''));

describe('JobsOnly accessibility', () => {
    it("opens a job's details on keyboard focus, not only on hover, and Escape closes them", async () => {
        const user = userEvent.setup();
        renderWithProviders(<JobsOnly model={model} selectedLegId={null} onSelectLeg={vi.fn()} />);
        expect(jobButtons().length).toBeGreaterThan(0);

        jobButtons()[0].focus();
        expect(await screen.findByRole('dialog')).toBeInTheDocument();
        await user.keyboard('{Escape}');
        await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    });

    it('names every job with its status in words, so colour is never the only signal', () => {
        renderWithProviders(<JobsOnly model={model} selectedLegId={null} onSelectLeg={vi.fn()} />);
        for (const b of jobButtons()) {
            expect(b.getAttribute('aria-label')).toMatch(/\.\s\S+.*\.\sPress to open this job\.$/);
        }
    });

    it('selects a job with the keyboard', async () => {
        const user = userEvent.setup();
        const onSelect = vi.fn();
        renderWithProviders(<JobsOnly model={model} selectedLegId={null} onSelectLeg={onSelect} />);
        jobButtons()[0].focus();
        await user.keyboard('{Enter}');
        expect(onSelect).toHaveBeenCalledTimes(1);
    });
});
