### Desks of the HoP, R&D and cargo: the queue, the papers and the letters of Central Command

visitor-paper-office = CentComm: office
visitor-paper-code-hop = HP
visitor-paper-code-rnd = RD
visitor-paper-code-cargo = CG
visitor-paper-money = { $amount } cr.
visitor-paper-no-station = Station
visitor-paper-no-signature = ______________
visitor-paper-department-hop = HOP-COM
visitor-paper-department-rnd = SCI
visitor-paper-department-cargo = SUP
visitor-paper-layout =
    ⠀[color=#1b487e]███░███░░░░██░░░░[/color]
    ⠀[color=#1b487e]░██░████░░░██░░░░[/color]      [head=3]Document form[/head]
    ⠀[color=#1b487e]░░█░██░██░░██░█░░[/color]            [head=3]NanoTrasen[/head]
    ⠀[color=#1b487e]░░░░██░░██░██░██░[/color] [bold]{ $station } { $department }[/bold]
    ⠀[color=#1b487e]░░░░██░░░████░███[/color]
    ============================================
    ⠀{ $title }
    ============================================
    Shift time and date: { $time } / { $date }
    Document number: №{ $number }
    Written by: { $name }
    Job: { $job }
    Date of birth: { $birth } (full years: { $age })
    Registered at: { $origin }

    { $body }

    Fee: { $count } units at { $price } cr., total { $total }

    Signature of the applicant: { $sign }
    ============================================
                                ⠀[italic]Place for a stamp and a signature[/italic]

## HoP
visitor-paper-need-hop = I need the Head of Personnel to certify a paper. It is called "{ $title }".
visitor-paper-hop-1-title = Application for temporary registration
visitor-paper-hop-1-body = I, { $name }, request temporary registration at { $station } under clause 14-B of the Regulations on Civilian Stay. I make no claim to a bunk, rations or a vote for the whole stay.
visitor-paper-hop-1-why = I need temporary registration on the station. You can't even sneeze officially without it.
visitor-paper-hop-2-title = Power of attorney for luggage
visitor-paper-hop-2-body = { $name } hereby authorizes the administration of { $station } to receive, keep and, if need be, apologize to the luggage. It gives no right to open, try on or eat the contents.
visitor-paper-hop-2-why = It is a power of attorney. My luggage flies separately, and somebody has to receive it.
visitor-paper-hop-3-title = Waiver of claims
visitor-paper-hop-3-body = I, { $name }, have been warned about meteors, decompression, clowns and other regular events. I have no claims against { $station } and undertake not to have any under article 7 of the Civil Liability Charter.
visitor-paper-hop-3-why = I waive my claims against the station. They say nobody insures you otherwise.

## R&D
visitor-paper-need-rnd = I need the science department to certify a paper, "{ $title }".
visitor-paper-rnd-1-title = Consent to take part in a study
visitor-paper-rnd-1-body = I, { $name }, agree to be observed by the science department of { $station }. I understand that extra limbs, glowing and foresight are not side effects.
visitor-paper-rnd-1-why = I am taking part in a study. They promised it hardly hurts.
visitor-paper-rnd-2-title = Request for a patent review
visitor-paper-rnd-2-body = { $name } reports the invention of a device of unknown purpose and asks the science department of { $station } to confirm that it will not explode within the warranty period.
visitor-paper-rnd-2-why = I want to patent an invention. No, nobody knows yet what it does.

## Cargo
visitor-paper-need-cargo = I need cargo to certify a paper, "{ $title }".
visitor-paper-cargo-1-title = Customs declaration
visitor-paper-cargo-1-body = I, { $name }, declare my belongings on a visit to { $station }. There are no weapons, living beings, former living beings or things that only pretend to be things.
visitor-paper-cargo-1-why = It is a declaration of my belongings. Nothing forbidden, honest.
visitor-paper-cargo-2-title = Waybill for a passing load
visitor-paper-cargo-2-body = { $name } asks the cargo department of { $station } to take a load aboard the next shuttle. The sender agrees that "next" is defined by the cargo department.
visitor-paper-cargo-2-why = I am sending a load with your shuttle. I need a waybill.

## Lists for the papers
visitor-paper-origin-1 = Mars, New Chicago
visitor-paper-origin-2 = Luna, Tycho City
visitor-paper-origin-3 = Earth, Novosibirsk
visitor-paper-origin-4 = Venus, Aphrodite City
visitor-paper-origin-5 = Titan, Port Huygens
visitor-paper-job-1 = Ventilation inspector
visitor-paper-job-2 = Ration taster
visitor-paper-job-3 = Forklift driver
visitor-paper-job-4 = Junior archivist
visitor-paper-station-1 = Station Centaur-9
visitor-paper-station-2 = Station Dawn-12
visitor-paper-station-3 = Station Pioneer-3
visitor-paper-stranger-1 = John Smithson
visitor-paper-stranger-2 = Mary Westerfield
visitor-paper-stranger-3 = A. N. Unknown

## Answers
station-visitor-option-papers = I have questions about your paper.
station-visitor-option-ask-name = State your full name.
station-visitor-option-ask-birth = State your date of birth.
station-visitor-option-ask-origin = Where are you registered?
station-visitor-option-ask-job = What is your job?
station-visitor-option-ask-reason = What is this paper, and why do you need it?
station-visitor-option-ask-total = What total fee should it say?
visitor-paper-answer-name = { $value }. Spelled exactly like that.
visitor-paper-answer-birth = { $value }, the same as in my passport.
visitor-paper-answer-origin = { $value }. I have been registered there for ages.
visitor-paper-answer-job = { $value }. Nothing exciting, but it pays.
visitor-paper-answer-total = They told me { $value }
visitor-say-talk-papers-1 = Of course, go ahead.
visitor-say-talk-papers-2 = Is something wrong with it?

## At the desk
visitor-say-desk-call-hop-1 = Head of Personnel! Is anybody here?
visitor-say-desk-call-hop-2 = Excuse me, do you take papers here?
visitor-say-desk-call-rnd-1 = Scientists! Come to the desk, please.
visitor-say-desk-call-rnd-2 = Is anybody from science here?
visitor-say-desk-call-cargo-1 = Cargo! Is anybody at the desk?
visitor-say-desk-call-cargo-2 = Could somebody from cargo come over?
visitor-say-desk-greet-1 = Hello, { $clerk }. I have a request.
visitor-say-desk-greet-hop-1 = Hello, { $clerk }. I need this certified: "{ $title }".
visitor-say-desk-greet-rnd-1 = Hello, { $clerk }. They say you certify "{ $title }".
visitor-say-desk-greet-cargo-1 = Hello, { $clerk }. Here is a paper for you: "{ $title }".
visitor-say-desk-paper-1 = Here, I am putting it on the table. Please check it.
visitor-say-desk-paper-2 = Here is the paper. It has to be faxed to CentComm afterwards.
visitor-say-desk-coming-1 = Me? Coming!
visitor-say-desk-coming-2 = Oh, my turn!
visitor-say-desk-aside-1 = Fine, I will wait over there.
visitor-say-desk-queue-1 = How much longer? The queue does not seem to move.
visitor-say-desk-nobody-1 = Nobody. I will come back later.
visitor-say-desk-tired-1 = How long can one wait? I will be back later.
visitor-say-desk-certified-1 = Great! Now it only has to be faxed to the CentComm office.
visitor-say-desk-unsigned-1 = Certify it or stamp a refusal. It is no use to me like this.
visitor-say-desk-denied-1 = Denied? Oh well... I have to redo it.
visitor-say-desk-denied-2 = Fine, you are right. Bureaucracy wins.
visitor-say-desk-denied-wrong-1 = Denied? But everything is correct there!
visitor-gesture-desk-paper-1 = takes out a folded paper.
visitor-gesture-desk-write-1 = carefully fills in a form.
visitor-gesture-desk-write-2 = crosses out a line and writes it again.
visitor-gesture-desk-nervous-1 = looks away.
visitor-mood-refused-1 = They turned my paper down. Bureaucrats.
visitor-mood-desk-waited-1 = I stood at the desk for nothing.
visitor-review-refused = They turned my papers down.
visitor-review-desk-waited = Nobody ever comes to the desk.
visitor-reason-refusal = an unfair refusal

## Letters of Central Command
visitor-letter-layout =
    ⠀[color=#1b487e]███░███░░░░██░░░░[/color]
    ⠀[color=#1b487e]░██░████░░░██░░░░[/color]      [head=3]Document form[/head]
    ⠀[color=#1b487e]░░█░██░██░░██░█░░[/color]            [head=3]NanoTrasen[/head]
    ⠀[color=#1b487e]░░░░██░░██░██░██░[/color] [bold]CentComm office[/bold]
    ⠀[color=#1b487e]░░░░██░░░████░███[/color]
    ============================================
    ⠀{ $title }
    ============================================
    Shift time and date: { $time } / { $date }
    Written by: Office of Central Command

    { $body }

    This letter was written automatically and needs no reply.
    ============================================
                                ⠀[italic]Place for stamps[/italic]
visitor-letter-fine-title = Notice of a fine
visitor-letter-fine =
    Document №{ $number } (applicant: { $name }) was certified and sent with mistakes:

    { $mistakes }

    { $fine } cr. have been taken from the station account. Check papers before you certify them.
visitor-letter-uncertified-title = Document not accepted
visitor-letter-uncertified = Document №{ $number } (applicant: { $name }) is not accepted: it has neither the stamp of a head nor the signature of an official. Certify it and send it again. No fine was charged.
visitor-letter-denied-title = Document not accepted
visitor-letter-denied = Document №{ $number } (applicant: { $name }) is marked as denied. Return it to the applicant instead of sending it here. No fine was charged.
visitor-letter-foreign-title = Document not accepted
visitor-letter-foreign = The office only takes papers of station visitors. For anything else use the main fax of Central Command.
visitor-letter-mistake-name = – name: "{ $wrong }" instead of "{ $right }";
visitor-letter-mistake-birth = – date of birth: { $wrong } instead of { $right };
visitor-letter-mistake-origin = – registration: "{ $wrong }" instead of "{ $right }";
visitor-letter-mistake-job = – job: "{ $wrong }" instead of "{ $right }";
visitor-letter-mistake-date = – date of the document: { $wrong } instead of { $right };
visitor-letter-mistake-station = – station: "{ $wrong }" instead of "{ $right }";
visitor-letter-mistake-sign = – the signature of the applicant is missing or belongs to somebody else;
visitor-letter-mistake-total = – total fee: { $wrong } instead of { $right };
