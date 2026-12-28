"""Credential-free local inspect/answer/close entrypoint; it never generates a response."""
import argparse
import json
from pathlib import Path
import sys

from relay_contract import RelayError, RelayPending, ContentionWait, publish_response, read_bounded, read_request, request_close
from relay_gm_pages import publish_gm_page, read_gm_page_reply, _closed as gm_page_closed, COMMAND_BYTES as GM_PAGE_COMMAND_BYTES
from relay_review import read_review, publish_verdict, publish_page_command, read_page_reply, _json, PAGE_COMMAND_BYTES


def output(value):
    # The worker is a JSON protocol even when stdout is a Windows pipe whose
    # default text encoding cannot represent the retained Unicode prompt.
    # JSON escapes keep Unicode exact for consumers using legacy pipe codepages;
    # packet/prompt files retain their original bytes, with no escaping rewrite.
    sys.stdout.buffer.write((json.dumps(value, ensure_ascii=True) + '\n').encode('utf8'))
    sys.stdout.buffer.flush()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest='command', required=True)
    commands.add_parser('inspect').add_argument('request', type=Path)
    gm_page=commands.add_parser('gm-page')
    gm_page.add_argument('request',type=Path)
    gm_page.add_argument('read_command',type=Path)
    answer = commands.add_parser('answer')
    answer.add_argument('request', type=Path)
    answer.add_argument('packet', type=Path)
    answer.add_argument('--adapter', required=True)
    commands.add_parser('review-inspect').add_argument('request', type=Path)
    review_answer = commands.add_parser('review-answer')
    review_answer.add_argument('request', type=Path)
    review_answer.add_argument('packet', type=Path)
    review_answer.add_argument('--adapter', required=True)
    review_page = commands.add_parser('review-page')
    review_page.add_argument('request',type=Path)
    review_page.add_argument('section')
    review_page.add_argument('read_command',type=Path)
    commands.add_parser('close').add_argument('queue', type=Path)
    args = parser.parse_args()
    try:
        if args.command == 'close':
            request_close(args.queue)
            output(dict(CloseRequested=True, ClosedObserved=False))
        elif args.command in ('review-inspect','review-answer','review-page'):
            directory = args.request.resolve()
            review = read_review(directory.parent,directory)
            if args.command == 'review-inspect':
                output(dict(Request=json.loads(review.header),Packet=review.packet.decode('utf8'),
                            Instructions=review.instructions.decode('utf8')))
            elif args.command == 'review-page':
                body=_json(read_bounded(args.read_command,limit=PAGE_COMMAND_BYTES,label='Reviewer page command'))
                identity=publish_page_command(review,args.section,body)
                # Wait for this exact read-only reply. Never issue a second
                # command on timeout or an uncertain publication.
                wait=ContentionWait()
                while True:
                    try:
                        output(read_page_reply(review,identity))
                        break
                    except RelayPending:
                        wait.wait(lambda: (review.queue/'close-request.json').exists()
                            or (review.queue/'closed.json').exists()
                            or (review.directory/'review-cancelled.json').exists()
                            or (review.directory/'review-reply.json').exists())
            else:
                publish_verdict(review,read_bounded(args.packet,limit=review.verdict_bytes,label='Reviewer verdict'),adapter_id=args.adapter)
                output(dict(Published=True,Executed=False,Accepted=False))
        else:
            directory = args.request.resolve()
            request = read_request(directory.parent, directory)
            if args.command == 'gm-page':
                body=_json(read_bounded(args.read_command,limit=GM_PAGE_COMMAND_BYTES,label='GM page command'))
                identity=publish_gm_page(request,body)
                wait=ContentionWait()
                while True:
                    try:
                        output(read_gm_page_reply(request,identity));break
                    except RelayPending:
                        wait.wait(lambda:gm_page_closed(request))
            elif args.command == 'inspect':
                header = json.loads(request.header_bytes)
                output(dict(Request=header, Prompt=request.prompt.decode('utf8'),
                            GameRequest=request.game_request.decode('utf8')))
            else:
                publish_response(request, read_bounded(args.packet, limit=request.limits.PacketBytes, label='Response packet'), adapter_id=args.adapter)
                output(dict(Published=True, Executed=False, Accepted=False))
        return 0
    except (RelayError, OSError, UnicodeError) as ex:
        print(type(ex).__name__ + ': ' + str(ex), file=sys.stderr)
        return 2


if __name__ == '__main__':
    sys.exit(main())
