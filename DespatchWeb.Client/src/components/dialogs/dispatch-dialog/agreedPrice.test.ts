import type {Mock} from 'vitest';
vi.mock('../../../api/agentQuoteRequestsApi', () => ({agentQuoteRequestsApi: {getLegs: vi.fn()}}));

import {agentQuoteRequestsApi} from '../../../api/agentQuoteRequestsApi';
import {findAgreedPrice} from './agreedPrice';
import type {AgentQuoteLeg, AgentQuoteReply} from '../../../types/agentQuoteRequests';

const getLegs = agentQuoteRequestsApi.getLegs as Mock;

const reply = (over: Partial<AgentQuoteReply>): AgentQuoteReply => ({
    quoteId: 1, agentId: 201, agentName: 'AgentOne', phone: '', bookingEmail: '', status: 'Accepted',
    price: 420, note: '', isCheapest: false, isChosen: true, ...over,
});
const leg = (replies: AgentQuoteReply[]): AgentQuoteLeg => ({
    postingId: 1, jobId: 42, legType: 'Pickup', town: 'St Louis', state: 'MO', postCode: '63101', replies,
});

describe('findAgreedPrice', () => {
    it('returns the price chosen for this agent', async () => {
        getLegs.mockResolvedValue([leg([reply({})])]);
        expect(await findAgreedPrice(42, 201)).toBe(420);
    });

    it('ignores a choice made for another agent', async () => {
        getLegs.mockResolvedValue([leg([reply({agentId: 999})])]);
        expect(await findAgreedPrice(42, 201)).toBeNull();
    });

    it('ignores a price that is not the chosen one', async () => {
        getLegs.mockResolvedValue([leg([reply({isChosen: false})])]);
        expect(await findAgreedPrice(42, 201)).toBeNull();
    });

    it('returns null when the quote service cannot be read', async () => {
        getLegs.mockRejectedValue(new Error('503'));
        expect(await findAgreedPrice(42, 201)).toBeNull();
    });
});
