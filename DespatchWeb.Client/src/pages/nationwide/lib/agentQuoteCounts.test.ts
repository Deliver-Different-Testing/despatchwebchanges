import type {AgentQuoteLeg, AgentQuoteReply} from '../../../types/agentQuoteRequests';
import {countPricedQuotes} from './agentQuoteCounts';

const reply = (over: Partial<AgentQuoteReply>): AgentQuoteReply => ({
    quoteId: 1, agentId: 1, agentName: 'A', phone: '', bookingEmail: '', status: 'Submitted',
    note: '', isCheapest: false, isChosen: false, ...over,
});
const leg = (replies: AgentQuoteReply[]): AgentQuoteLeg => ({
    postingId: 1, jobId: 1, legType: 'Delivery', town: '', state: '', postCode: '', replies,
});

describe('countPricedQuotes', () => {
    it('counts only replies that carry a price, per agent, across legs', () => {
        const counts = countPricedQuotes([
            leg([
                reply({quoteId: 1, agentId: 1, price: 150}),
                reply({quoteId: 2, agentId: 2, status: 'DeclinedByAgent', price: null}),
                reply({quoteId: 3, agentId: 3, status: 'Requested'}),
            ]),
            leg([reply({quoteId: 4, agentId: 1, price: 90})]),
        ]);
        expect(counts).toEqual({1: 2});
    });

    it('is empty without legs', () => {
        expect(countPricedQuotes(undefined)).toEqual({});
    });
});
