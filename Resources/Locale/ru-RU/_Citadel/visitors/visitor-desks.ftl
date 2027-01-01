### Стойки ГП, РНД и карго: очередь, документы и письма ЦК

visitor-paper-office = ЦК: канцелярия
visitor-paper-code-hop = ПД
visitor-paper-code-rnd = НО
visitor-paper-code-cargo = СН
visitor-paper-money = { $amount } кр.
visitor-paper-no-station = Станция
visitor-paper-no-signature = ______________
visitor-paper-department-hop = ПД-КОМ
visitor-paper-department-rnd = НИО
visitor-paper-department-cargo = СНБ
visitor-paper-layout =
    ⠀[color=#1b487e]███░███░░░░██░░░░[/color]
    ⠀[color=#1b487e]░██░████░░░██░░░░[/color]      [head=3]Бланк документа[/head]
    ⠀[color=#1b487e]░░█░██░██░░██░█░░[/color]            [head=3]НаноТрейзен[/head]
    ⠀[color=#1b487e]░░░░██░░██░██░██░[/color] [bold]{ $station } { $department }[/bold]
    ⠀[color=#1b487e]░░░░██░░░████░███[/color]
    ============================================
    ⠀{ $title }
    ============================================
    Время от начала смены и дата: { $time } / { $date }
    Номер документа: №{ $number }
    Составитель документа: { $name }
    Должность составителя: { $job }
    Дата рождения: { $birth } (полных лет: { $age })
    Место регистрации: { $origin }

    { $body }

    Сбор: { $count } ед. по { $price } кр., итого { $total }

    Подпись заявителя: { $sign }
    ============================================
                                ⠀[italic]Место для печати и подписи[/italic]

## ГП
visitor-paper-need-hop = Мне нужно заверить документ у главы персонала. Называется «{ $title }».
visitor-paper-hop-1-title = Заявление о временной регистрации
visitor-paper-hop-1-body = Я, { $name }, прошу оформить временную регистрацию на объекте «{ $station }» согласно пункту 14-Б Положения о пребывании гражданских лиц. Обязуюсь не претендовать на койко-место, паёк и голосование в течение всего срока пребывания.
visitor-paper-hop-1-why = Мне нужна временная регистрация на станции. Без неё даже чихнуть официально нельзя.
visitor-paper-hop-2-title = Доверенность на получение багажа
visitor-paper-hop-2-body = Настоящим { $name } доверяет администрации объекта «{ $station }» получать, хранить и при необходимости извиняться перед багажом. Доверенность не даёт права вскрывать, примерять и съедать содержимое.
visitor-paper-hop-2-why = Это доверенность. Мой багаж летит отдельно, и кто-то должен его принять.
visitor-paper-hop-3-title = Отказ от претензий
visitor-paper-hop-3-body = Я, { $name }, предупреждён(а) о метеоритах, разгерметизации, клоунах и иных штатных явлениях. Претензий к объекту «{ $station }» не имею и обязуюсь не иметь в соответствии со статьёй 7 Устава о гражданской ответственности.
visitor-paper-hop-3-why = Я отказываюсь от претензий к станции. Говорят, без этого не страхуют.
visitor-paper-hop-4-title = Запрос справки о несудимости
visitor-paper-hop-4-body = Прошу подтвердить, что { $name } на момент обращения не числится в розыске, не удерживается и не является предметом спора между отделами объекта «{ $station }». Справка действительна до первого нарушения.
visitor-paper-hop-4-why = Нужна справка, что за мной ничего не числится. Для новой работы.
visitor-paper-hop-5-title = Уведомление о смене должности
visitor-paper-hop-5-body = Уведомляю, что { $name }, занимая должность «{ $job }», намерен(а) рассмотреть предложения иных работодателей. Действующие обязательства перед корпорацией сохраняются в части, не противоречащей здравому смыслу.
visitor-paper-hop-5-why = Хочу сменить работу. По закону надо уведомить корпорацию.

## РНД
visitor-paper-need-rnd = Мне нужно, чтобы научный отдел заверил документ «{ $title }».
visitor-paper-rnd-1-title = Согласие на участие в исследовании
visitor-paper-rnd-1-body = Я, { $name }, добровольно соглашаюсь на наблюдение со стороны научного отдела объекта «{ $station }». Мне разъяснено, что лишние конечности, свечение и дар предвидения не считаются побочными эффектами.
visitor-paper-rnd-1-why = Я участвую в исследовании. Обещали, что почти не больно.
visitor-paper-rnd-2-title = Заявка на патентную экспертизу
visitor-paper-rnd-2-body = { $name } заявляет об изобретении устройства неизвестного назначения и просит научный отдел объекта «{ $station }» подтвердить, что оно не взорвётся в течение гарантийного срока.
visitor-paper-rnd-2-why = Я хочу запатентовать изобретение. Нет, что оно делает, пока неизвестно.
visitor-paper-rnd-3-title = Акт передачи образцов
visitor-paper-rnd-3-body = { $name } передаёт, а научный отдел объекта «{ $station }» принимает образцы в закрытой таре. Тара возврату не подлежит. Если тара возвращается сама, следует немедленно вызвать охрану.
visitor-paper-rnd-3-why = Передаю образцы вашей науке. Нужно, чтобы всё было по акту.

## Карго
visitor-paper-need-cargo = Мне нужно, чтобы снабжение заверило документ «{ $title }».
visitor-paper-cargo-1-title = Таможенная декларация
visitor-paper-cargo-1-body = Я, { $name }, декларирую личные вещи при посещении объекта «{ $station }». Среди них нет оружия, живых существ, бывших живых существ и предметов, которые только притворяются предметами.
visitor-paper-cargo-1-why = Это декларация на мои вещи. Ничего запрещённого, честно.
visitor-paper-cargo-2-title = Накладная на попутный груз
visitor-paper-cargo-2-body = { $name } просит отдел снабжения объекта «{ $station }» принять попутный груз к отправке ближайшим шаттлом. Отправитель согласен, что понятие «ближайший» определяется отделом снабжения.
visitor-paper-cargo-2-why = Отправляю груз вашим шаттлом. Нужна накладная.
visitor-paper-cargo-3-title = Претензия по недостаче
visitor-paper-cargo-3-body = { $name } заявляет о недостаче при получении груза на объекте «{ $station }» и просит признать её недоразумением, стихийным бедствием либо работой отдела снабжения.
visitor-paper-cargo-3-why = Мне недовезли груз. Пусть снабжение признает недостачу.

## Списки для документов
visitor-paper-origin-1 = Марс, Нью-Чикаго
visitor-paper-origin-2 = Луна, город Тихо
visitor-paper-origin-3 = Земля, Новосибирск
visitor-paper-origin-4 = Венера, Афродита-Сити
visitor-paper-origin-5 = Титан, порт Гюйгенс
visitor-paper-origin-6 = Европа, станция «Лёд-4»
visitor-paper-origin-7 = Церера, кольцо Б
visitor-paper-origin-8 = Ганимед, Северный купол
visitor-paper-job-1 = Инспектор по вентиляции
visitor-paper-job-2 = Дегустатор пайков
visitor-paper-job-3 = Водитель погрузчика
visitor-paper-job-4 = Младший архивариус
visitor-paper-job-5 = Настройщик арф
visitor-paper-station-1 = Станция «Кентавр-9»
visitor-paper-station-2 = Станция «Заря-12»
visitor-paper-station-3 = Станция «Пионер-3»
visitor-paper-station-4 = Станция «Обочина»
visitor-paper-stranger-1 = Джон Смитсон
visitor-paper-stranger-2 = Мария Вестерфилд
visitor-paper-stranger-3 = И. И. Неизвестный
visitor-paper-stranger-4 = Кларк Одуванчиков

## Ответы на вопросы
station-visitor-option-papers = У меня вопросы по вашему документу.
station-visitor-option-ask-name = Назовите ваше полное имя.
station-visitor-option-ask-birth = Назовите дату рождения.
station-visitor-option-ask-origin = Где вы зарегистрированы?
station-visitor-option-ask-job = Кем вы работаете?
station-visitor-option-ask-reason = Что это за документ и зачем он вам?
station-visitor-option-ask-total = Какая сумма сбора должна быть указана?
visitor-paper-answer-name = { $value }. Именно так и пишется.
visitor-paper-answer-birth = { $value }, у меня и в паспорте так.
visitor-paper-answer-origin = { $value }. Это мой адрес уже много лет.
visitor-paper-answer-job = { $value }. Ничего интересного, но на жизнь хватает.
visitor-paper-answer-total = Мне насчитали { $value }
visitor-say-talk-papers-1 = Конечно, спрашивайте.
visitor-say-talk-papers-2 = А что с ним не так?
visitor-say-talk-papers-3 = Вопросы? Хорошо, давайте проверим.

## У стойки
visitor-say-desk-call-hop-1 = Глава персонала! Есть кто-нибудь?
visitor-say-desk-call-hop-2 = Мне нужен глава персонала. Можно вас к окошку?
visitor-say-desk-call-hop-3 = Простите, тут принимают документы?
visitor-say-desk-call-hop-4 = Эй, у окошка человек с бумагами!
visitor-say-desk-call-rnd-1 = Учёные! Подойдите к стойке, пожалуйста.
visitor-say-desk-call-rnd-2 = Есть кто-нибудь из научного отдела?
visitor-say-desk-call-rnd-3 = Наука, вы там живы? Я у стойки.
visitor-say-desk-call-cargo-1 = Снабжение! Есть кто на приёме?
visitor-say-desk-call-cargo-2 = Можно кого-нибудь из карго к стойке?
visitor-say-desk-call-cargo-3 = Грузчики, ау! Тут клиент ждёт.
visitor-say-desk-greet-1 = Здравствуйте, { $clerk }. У меня к вам просьба.
visitor-say-desk-greet-2 = О, { $clerk }, наконец-то! Поможете?
visitor-say-desk-greet-hop-1 = Здравствуйте, { $clerk }. Мне нужно заверить «{ $title }».
visitor-say-desk-greet-hop-2 = { $clerk }, добрый день! Вот, «{ $title }». Посмотрите?
visitor-say-desk-greet-rnd-1 = Здравствуйте, { $clerk }. Сказали, что «{ $title }» заверяют у вас.
visitor-say-desk-greet-rnd-2 = { $clerk }, добрый день! Нужна ваша подпись: «{ $title }».
visitor-say-desk-greet-cargo-1 = Здравствуйте, { $clerk }. Принимайте бумагу: «{ $title }».
visitor-say-desk-greet-cargo-2 = { $clerk }, добрый день! «{ $title }» – это ведь к вам?
visitor-say-desk-paper-1 = Вот, кладу на стол. Проверьте, пожалуйста.
visitor-say-desk-paper-2 = Вот документ. Потом его надо отправить факсом в ЦК.
visitor-say-desk-paper-3 = Держите. Если всё верно, нужна печать и отправка в канцелярию ЦК.
visitor-say-desk-coming-1 = Меня? Иду!
visitor-say-desk-coming-2 = О, моя очередь!
visitor-say-desk-coming-3 = Да-да, уже подхожу.
visitor-say-desk-aside-1 = Хорошо, подожду в сторонке.
visitor-say-desk-aside-2 = Понял{ $a }, не мешаю. Я рядом.
visitor-say-desk-queue-1 = Долго ещё? Очередь будто не движется.
visitor-say-desk-queue-2 = Кто последний? А, это я.
visitor-say-desk-queue-3 = Надеюсь, там не уйдут на обед прямо передо мной.
visitor-say-desk-nobody-1 = Никого. Зайду попозже.
visitor-say-desk-nobody-2 = Похоже, приёма сегодня нет. Ладно, потом.
visitor-say-desk-tired-1 = Сколько можно ждать? Вернусь позже.
visitor-say-desk-tired-2 = Всё, ноги гудят. Зайду в другой раз.
visitor-say-desk-certified-1 = Отлично! Осталось отправить факсом в канцелярию ЦК.
visitor-say-desk-certified-2 = Спасибо! Теперь в ЦК, и я сразу расплачусь.
visitor-say-desk-unsigned-1 = Так заверьте его или поставьте отказ. Мне он в таком виде не нужен.
visitor-say-desk-unsigned-2 = Но здесь ещё ни печати, ни подписи.
visitor-say-desk-denied-1 = Отказано? Эх... Придётся переделывать.
visitor-say-desk-denied-2 = Вот ведь. И где там ошибка-то?
visitor-say-desk-denied-3 = Ладно, ваша правда. Бюрократия победила.
visitor-say-desk-denied-wrong-1 = Отказано? Но там всё верно, я три раза проверял{ $a }!
visitor-say-desk-denied-wrong-2 = И что не так? Там же всё правильно!
visitor-gesture-desk-paper-1 = достаёт сложенный документ.
visitor-gesture-desk-paper-2 = разглаживает бумагу.
visitor-gesture-desk-write-1 = старательно заполняет бланк.
visitor-gesture-desk-write-2 = зачёркивает строчку и пишет заново.
visitor-gesture-desk-write-3 = грызёт ручку, перечитывая документ.
visitor-gesture-desk-nervous-1 = отводит взгляд.
visitor-gesture-desk-nervous-2 = нервно поправляет воротник.
visitor-mood-refused-1 = Мне завернули документ. Бюрократы.
visitor-mood-desk-waited-1 = Простоял{ $a } у стойки, и всё впустую.
visitor-review-refused = Завернули мои документы.
visitor-review-desk-waited = У стойки никого не дождаться.
visitor-reason-refusal = несправедливый отказ

## Письма ЦК
visitor-letter-layout =
    ⠀[color=#1b487e]███░███░░░░██░░░░[/color]
    ⠀[color=#1b487e]░██░████░░░██░░░░[/color]      [head=3]Бланк документа[/head]
    ⠀[color=#1b487e]░░█░██░██░░██░█░░[/color]            [head=3]НаноТрейзен[/head]
    ⠀[color=#1b487e]░░░░██░░██░██░██░[/color] [bold]Канцелярия ЦК[/bold]
    ⠀[color=#1b487e]░░░░██░░░████░███[/color]
    ============================================
    ⠀{ $title }
    ============================================
    Время от начала смены и дата: { $time } / { $date }
    Составитель документа: Канцелярия Центрального Командования

    { $body }

    Письмо составлено автоматически и не требует ответа.
    ============================================
                                ⠀[italic]Место для печатей[/italic]
visitor-letter-fine-title = Уведомление о штрафе
visitor-letter-fine =
    Документ №{ $number } (заявитель: { $name }) был заверен и отправлен с ошибками:

    { $mistakes }

    Со счёта станции списано { $fine } кр. Впредь проверяйте документы до заверения.
visitor-letter-uncertified-title = Документ не принят
visitor-letter-uncertified = Документ №{ $number } (заявитель: { $name }) не принят: нет печати главы отдела или подписи уполномоченного лица. Заверьте документ и отправьте его снова. Штраф не начислен.
visitor-letter-denied-title = Документ не принят
visitor-letter-denied = На документе №{ $number } (заявитель: { $name }) стоит отказ. Отправлять его в канцелярию не нужно, верните документ заявителю. Штраф не начислен.
visitor-letter-foreign-title = Документ не принят
visitor-letter-foreign = Канцелярия принимает только документы посетителей станции. По остальным вопросам обращайтесь на основной факс Центрального Командования.
visitor-letter-mistake-name = – имя заявителя: указано «{ $wrong }», верно «{ $right }»;
visitor-letter-mistake-birth = – дата рождения: указано { $wrong }, верно { $right };
visitor-letter-mistake-origin = – место регистрации: указано «{ $wrong }», верно «{ $right }»;
visitor-letter-mistake-job = – должность: указано «{ $wrong }», верно «{ $right }»;
visitor-letter-mistake-date = – дата документа: указано { $wrong }, верно { $right };
visitor-letter-mistake-station = – название станции: указано «{ $wrong }», верно «{ $right }»;
visitor-letter-mistake-sign = – подпись заявителя отсутствует или принадлежит другому лицу;
visitor-letter-mistake-total = – сумма сбора: указано { $wrong }, верно { $right };
