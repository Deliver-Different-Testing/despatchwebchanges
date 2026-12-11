import {screen} from '@testing-library/react';
import {renderWithMantine} from '../../../test/utils';
import type {AgentComplianceBadge} from '../../../types/agent';
import {ComplianceBadge} from './ComplianceBadge';

const badge = (overrides: Partial<AgentComplianceBadge> = {}): AgentComplianceBadge => ({
    key: 'approved',
    label: 'TSA: approved',
    tone: 'green',
    detail: 'Source says "Active", as at 10 Dec 2026, entered by Ralph',
    ...overrides,
});

describe('ComplianceBadge', () => {
    it('shows the words, an icon and the as-at date', () => {
        const {container} = renderWithMantine(<ComplianceBadge badge={badge()}/>);

        expect(screen.getByText('TSA: approved')).toBeInTheDocument();
        expect(screen.getByText('as at 10 Dec 2026')).toBeInTheDocument();
        expect(container.querySelector('svg')).not.toBeNull();
    });

    it.each([
        ['approved', 'green'],
        ['expires_soon', 'amber'],
        ['pending', 'amber'],
        ['expired', 'red'],
        ['not_approved', 'red'],
        ['out_of_date', 'grey'],
    ] as const)('renders %s (%s) with its words and an icon', (key, tone) => {
        const {container} = renderWithMantine(
            <ComplianceBadge badge={badge({key, tone, label: `TSA: ${key}`})}/>,
        );

        expect(screen.getByText(`TSA: ${key}`)).toBeInTheDocument();
        expect(container.querySelector('svg')).not.toBeNull();
    });

    it('omits the as-at text when the detail carries no date', () => {
        renderWithMantine(<ComplianceBadge badge={badge({detail: 'approved'})}/>);

        expect(screen.queryByText(/as at/)).not.toBeInTheDocument();
    });
});
