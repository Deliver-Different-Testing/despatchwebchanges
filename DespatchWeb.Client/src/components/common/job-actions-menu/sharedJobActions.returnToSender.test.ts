import {canReturnToSender, returnToSenderAction} from './sharedJobActions';
import {clearSessionContext, setSessionContext} from '../../../api/session';
import {sessionContextFixture} from '../../../test/utils/sessionContextFixture';
import type {DispatchJob} from '../../../types/dispatchJob';

const job = (overrides: Partial<DispatchJob> = {}): DispatchJob =>
    ({id: 5, jobNo: 'E5', parentId: 0, isAgentJob: false, isBulkJob: false, isArchived: false, ...overrides}) as DispatchJob;

const asDispatcher = (canBookReturn: boolean) =>
    setSessionContext(sessionContextFixture({canBookReturn}));

describe('Return to sender availability', () => {
    afterEach(() => clearSessionContext());

    it('is offered to a caller with the Book return action on an ordinary job', () => {
        asDispatcher(true);

        expect(canReturnToSender(job())).toBe(true);
        expect(returnToSenderAction.available(job())).toBe(true);
        expect(returnToSenderAction).toMatchObject({id: 'returnToSender', label: 'Return to sender', icon: 'undo'});
    });

    it('is never offered without the Book return action', () => {
        asDispatcher(false);

        expect(canReturnToSender(job())).toBe(false);
    });

    it.each([
        ['a void job', {void: true}],
        ['a resolved-void job', {resolvedIsVoid: true}],
        ['a pre-booked job', {preBook: true}],
        ['an agent job', {isAgentJob: true}],
        ['a split or multi-stop leg', {parentId: 3}],
        ['a bulk row not yet live', {isBulkJob: true}],
    ])('is not offered for %s', (_name, overrides) => {
        asDispatcher(true);

        expect(canReturnToSender(job(overrides as Partial<DispatchJob>))).toBe(false);
    });

    it('is offered for a bulk row that is already live, returning the live job behind it', () => {
        asDispatcher(true);

        expect(canReturnToSender(job({isBulkJob: true, linkedJobId: 77}))).toBe(true);
    });
});
