(function (global) {
  'use strict';

  var ru = {
    'nav.all': 'Все арты', 'count.chars': '{count} перс.', 'common.unknown': '—', 'forms.noCharacter': '— без персонажа —', 'forms.tagPlaceholder': 'тег...', 'folder.unnamed': 'Без папки', 'nav.games': 'По играм', 'nav.folders': 'Папки', 'nav.tags': 'Теги', 'nav.favs': 'Избранное', 'nav.back': 'Назад',
    'search.placeholder': 'Поиск...', 'search.arts': 'Поиск артов…', 'search.character': 'Поиск персонажа…',
    'hide.show': 'Показать скрытые арты', 'hide.hide': 'Скрытые арты видны — нажмите, чтобы спрятать',
    'spoiler.toggle.off': 'Раскрыть спойлеры', 'spoiler.toggle.on': 'Спойлеры раскрыты — нажмите, чтобы скрыть',
    'spoiler.reveal': 'Открыть спойлер',
    'hidden.toggle.off': 'Показать скрытые арты', 'hidden.toggle.on': 'Скрыть скрытые арты',
    'drop.allArts': 'Отпустите, чтобы добавить во Все арты',
    'toast.importSummary': 'Импортировано: {imported} · пропущено: {skipped} · ошибок: {errors}',
    'settings.tooltip': 'Настройки', 'add.button': '+ Добавить',
    'boot.loading': 'Загрузка', 'boot.connecting': 'Подключение к серверу...', 'boot.failed.title': 'Ошибка запуска', 'boot.failed.detail': 'Этап: {stage}. {detail}',
    'system.spoiler': 'Спойлер',
    'window.min': 'Свернуть', 'window.max': 'Развернуть', 'window.restore': 'Свернуть в окно', 'window.close': 'Закрыть',
    'common.save': 'Сохранить', 'common.cancel': 'Отмена', 'common.delete': 'Удалить', 'common.error': 'Ошибка', 'common.ok': 'ОК', 'common.retry': 'Повторить',
    'common.empty': 'Пусто', 'common.add': 'Добавить', 'common.edit': 'Редактировать', 'common.rename': 'Переименовать',
    'common.close': 'Закрыть', 'common.open': 'Открыть', 'common.copy': 'Копировать', 'common.move': 'Переместить',
    'common.import': 'Импорт', 'common.export': 'Экспорт', 'common.loading': 'Загрузка…', 'common.none': 'Ничего не найдено',
    'forms.name': 'Название', 'forms.game': 'Игра', 'forms.character': 'Персонаж', 'forms.folder': 'Папка',
    'forms.tags': 'Теги', 'forms.action': 'Действие', 'forms.target': 'Целевой раздел', 'forms.title': 'Заголовок',
    'forms.url': 'Ссылка', 'forms.color': 'Цвет', 'forms.palette': 'Палитра', 'forms.newTag': 'Новый тег',
    'forms.existingTags': 'Существующие теги', 'forms.newTags': 'Новые теги (через запятую)',
    'copy.move.title': 'Перенос артов', 'copy.move': 'Переместить арты?', 'copy.copy': 'Копировать арты?',
    'copy.move.done': 'Перемещено: {count}', 'copy.copy.done': 'Скопировано: {count}', 'copy.failed': 'Ошибка переноса: {message}',
    'toast.saved': 'Сохранено', 'toast.deleted': 'Удалено', 'toast.cancelled': 'Отменено', 'toast.linkCopied': 'Ссылка скопирована',
    'toast.artCopied': 'Изображение скопировано',
    'update.available': 'Доступно обновление ArtVault {version}. Подробности в «Настройки → О программе».',
    'toast.artCopyFailed': 'Не удалось скопировать изображение',
    'context.copyArt': 'Копировать изображение',
    'toast.importReady': 'Импорт .artvault…', 'toast.exportReady': 'Экспорт .artvault…', 'toast.selectArts': 'Выберите арты',
    'toast.noArts': 'Нет артов', 'toast.imported': 'Импортировано {count}', 'toast.error': 'Ошибка: {message}',
    'toast.added': 'Добавлено {count}', 'toast.updated': 'Обновлено', 'toast.tagCreated': 'Тег «{tag}» создан',
    'toast.tagDeleted': 'Тег «{tag}» удалён', 'toast.packageError': 'Ошибка package',
    'import.title': 'Импорт', 'import.selectFile': 'Выберите файл', 'import.all': 'Импортировать всё',
    'import.selected': 'Импортировать выбранное', 'import.scope': 'Область импорта',
    'export.title': 'Экспорт', 'export.ready': 'Экспорт готов · {size}',
    'trash.title': 'Корзина', 'trash.empty': 'Корзина пуста', 'trash.emptyHint': 'Здесь появятся удалённые арты этого профиля.',
    'trash.restore': 'Восстановить', 'trash.restored': 'Арт восстановлен', 'trash.purge': 'Удалить навсегда',
    'trash.pending': 'Удаление не завершено', 'trash.retry': 'Повторить удаление',
    'trash.fileLocked': 'Не удалось удалить файл. Закройте программы, в которых он открыт, и повторите удаление.',
    'trash.purgeTitle': 'Удалить арт навсегда?', 'trash.purgeMessage': 'Файл будет удалён с диска. Восстановить его из корзины уже не получится.',
    'trash.previous': 'Назад', 'trash.next': 'Далее', 'trash.moved': 'Арт перемещён в корзину', 'trash.movedCount': 'В корзину перемещено: {items}',
    'art.clipboardName': 'Изображение из буфера',
    'confirm.deleteArt.title': 'Удалить арт?', 'confirm.deleteArt.message': 'Арт переместится в корзину этого профиля.',
    'confirm.deleteAll.title': 'Переместить все арты в корзину?', 'confirm.deleteAll.message': 'В корзину этого профиля попадут все {arts}.',
    'confirm.deleteAll.confirmTitle': 'Подтвердите перемещение в корзину',
    'confirm.deleteAll.confirmMessage': 'Все {arts} в этом профиле будут перемещены в корзину.<br><br>Введите <b>{phrase}</b>, чтобы продолжить.',
    'confirm.deleteAll.phrase': 'УДАЛИТЬ',
    'confirm.deleteAll.phraseHint': 'Введите «{phrase}»',
    'confirm.deleteSelected.title': 'Удалить выбранные арты?',
    'confirm.deleteSelected.message': 'Выбранные {arts} переместятся в корзину.',
    'confirm.deleteCharacter.title': 'Удалить персонажа?',
    'confirm.deleteCharacter.message': 'Персонаж и все его арты будут удалены.',
    'confirm.deleteCharacter.messageArts': 'Персонаж «{name}» будет удалён, а связанные {arts} переместятся в корзину.',
    'confirm.deleteGame.title': 'Удалить игру?', 'confirm.deleteFolder.title': 'Удалить папку?', 'confirm.deleteFolder.message': 'Арты останутся, но будут отвязаны от этой папки.',
    'confirm.deleteTag.title': 'Удалить тег?', 'confirm.deleteTag.message': 'Тег «{tag}» будет убран со всех артов.',
    'confirm.import.title': 'Импортировать?', 'confirm.import.ok': 'Импортировать',
    'boot.openServer.title': 'Откройте через сервер', 'boot.openServer.message': 'Не открывайте файл напрямую.<br>Запустите <b style="color:var(--accent)">start.bat</b> в папке ArtVault — браузер откроется сам.<br><br>Или вручную: <code style="color:var(--accent)">http://localhost:3847</code>',
    'boot.serverOffline.title': 'Сервер не запущен', 'boot.serverOffline.message': 'Запустите <b style="color:var(--accent)">start.bat</b> и подождите несколько секунд.<br><br>Адрес: <code style="color:var(--accent)">http://localhost:3847</code>',
    'boot.loadError.title': 'Ошибка загрузки', 'boot.loadError.detail': 'Проверьте консоль (F12) и перезапустите start.bat.',
    'profile.switchFailed': 'Не удалось переключить профиль', 'profile.switchTimeout': 'Переключение профиля превысило время ожидания',
    'common.selected': 'Выбрано: {count}', 'common.select': 'Выбрать', 'common.selection': 'Выбор ✓', 'common.clearSelection': 'Снять выбор',
    'common.all': 'Все', 'common.continue': 'Продолжить', 'common.apply': 'Применить', 'common.create': 'Создать', 'common.reset': 'Сбросить',
    'common.editData': 'Редактировать данные', 'common.noName': 'Без имени', 'common.preview': 'превью', 'common.noGame': '— без игры —',
    'common.noCharacter': '— без персонажа —', 'common.createNew': '✦ Создать...', 'common.art': 'Арт #{id}',
    'nav.home': 'Главная', 'nav.collection': 'Коллекция', 'nav.recent': 'Последнее', 'nav.gallery': 'Галерея',
    'count.arts': '{count} арт', 'count.characters': '{count} персонаж', 'count.games': '{count} игра',
    'bulk.migrate': 'В другой раздел', 'bulk.tags': 'Теги', 'bulk.delete': 'Удалить', 'bulk.noArtsSelected': 'Выберите арты', 'bulk.noTarget': 'Нет доступного раздела для переноса',
    'bulk.targetMissing': 'Не выбран целевой раздел', 'bulk.title': 'Перенос артов', 'bulk.from': 'из {profile}',
    'bulk.moveHint': 'После успешного копирования удалить исходные арты', 'bulk.copyHint': 'Оставить арты и в текущем разделе',
    'bulk.moveSourceDelete': ' Исходные файлы будут удалены только после успешного переноса.', 'bulk.failed': 'ошибок: {count}',
    'bulk.deletePartial': 'Удалено: {ok}, ошибок: {fail}',
    'bulk.dup.singleTitle': 'Арт уже есть в целевом разделе',
    'bulk.dup.singleMessage': '«{title}» уже есть в {profile}. Что сделать?',
    'bulk.dup.bulkTitle': 'Совпадения в целевом разделе',
    'bulk.dup.bulkMessage': '{count} из выбранных уже есть в {profile}. Для совпадений выберите действие:',
    'bulk.dup.policy': 'Для совпадающих артов',
    'bulk.dup.replace': 'Перенести с заменой',
    'bulk.dup.replaceHint': 'Обновить существующий арт в целевом разделе',
    'bulk.dup.copyAnyway': 'Копировать ещё раз',
    'bulk.dup.copyHint': 'Создать второй экземпляр в целевом разделе',
    'bulk.dup.leave': 'Оставить на месте',
    'bulk.dup.leaveHint': 'Не переносить совпадающие арты',
    'bulk.dup.delete': 'Удалить эти арты',
    'bulk.dup.deleteHint': 'Удалить из раздела {profile} (откуда переносите). В целевом разделе ничего не меняется',
    'bulk.dup.view': 'Просмотреть совпадающие арты',
    'bulk.dup.viewEmpty': 'Не удалось открыть превью',
    'bulk.dup.replaced': 'заменено: {count}',
    'bulk.dup.skipped': 'пропущено: {count}',
    'bulk.dup.deleted': 'удалено в источнике: {count}',
    'bulk.tagsForArts': 'Теги для {arts}', 'bulk.selectedTags': 'Существующие теги', 'bulk.newTags': 'Новые теги (через запятую)',
    'bulk.tagInstruction': '☑ — добавить, ☐ — убрать с выбранных', 'bulk.noTags': 'Нет тегов — введите новые ниже',
    'sort.label': 'Сортировка:', 'sort.date': 'По дате', 'sort.game': 'По игре', 'sort.character': 'По персонажу',
    'sort.characters': 'Персонажи:', 'sort.alphabetical': 'По алфавиту', 'sort.manual': 'Свой порядок',
    'empty.firstArt': 'Добавьте первый арт', 'empty.noOne': 'Никого не найдено', 'empty.tryAnother': 'Попробуйте другое имя или очистите поиск',
    'empty.noArts': 'Нет артов', 'empty.dropFiles': 'Нажмите, ПКМ или перетащите файлы сюда', 'empty.dropFilesHere': 'Нажмите, ПКМ или перетащите файлы в эту область',
    'empty.addToFolder': 'Добавьте арты в папку через ✎ на арте', 'empty.favorite': 'Нажмите ❤ на арте', 'empty.noArtsWithTag': 'Нет артов с этим тегом',
    'empty.noTags': 'Нет тегов', 'empty.createTag': 'ПКМ по пустому месту — создать тег, или «Управление тегами»',
    'tag.hidden': 'скрыт', 'tag.hiding': 'скрывающий', 'tag.manage': 'Управление тегами', 'tag.new': 'Новый тег',
    'tag.edit': 'Изменить тег', 'tag.namePlaceholder': 'название тега', 'tag.customColor': 'Свой цвет',
    'tag.hidingTitle': 'Скрывающий тег', 'tag.hidingHint': 'Арты с этим тегом скрыты, пока не включён переключатель с глазиком в шапке',
    'tag.resetColor': 'Сбросить цвет', 'tag.colorReset': 'Цвет сброшен', 'tag.enterName': 'Введите название',
    'tag.systemRename': 'Системный тег нельзя переименовать', 'tag.exists': 'Такой тег уже есть', 'tag.created': 'Тег «{tag}» создан',
    'tag.updated': 'Тег обновлён', 'tag.noneYet': 'Тегов пока нет — создайте выше', 'tag.hiddenShort': ' · скрывающий',
    'tag.createHint': 'Скрыт, пока не включён глазик в шапке', 'tag.noneInCollection': 'Нет тегов в коллекции',
    'art.add': 'Добавить арт', 'art.edit': 'Редактировать', 'art.rename': 'Переименовать арт', 'art.renamed': 'Арт переименован',
    'art.title': 'Название арта', 'art.titlePlaceholder': 'Название этого арта', 'art.noFile': 'Выберите изображения или папки',
    'art.url': 'Загрузить по URL', 'art.loadingUrl': 'Загружаю...', 'art.notImage': 'Не изображение', 'art.ready': '✓ Готово',
    'art.dropFolders': 'Перетащите папки или <u style="cursor:pointer">нажмите для выбора</u>', 'art.folderCharacter': 'папка = персонаж · Chrome/Edge',
    'art.dropFiles': 'Перетащите файлы или нажмите', 'art.tagPlaceholder': 'тег...', 'art.selectExistingTags': 'Выберите из существующих · новые — в разделе «Теги»',
    'game.new': 'Новая игра', 'game.edit': 'Редактировать игру', 'game.code': 'Код', 'game.fullName': 'Полное название',
    'game.fieldsRequired': 'Заполните поля', 'game.codeExists': 'Такой код есть', 'game.added': 'Игра добавлена', 'game.deleted': 'Игра удалена',
    'character.new': 'Новый персонаж', 'character.added': 'Персонаж добавлен', 'character.created': 'Персонаж создан',
    'folder.new': 'Новая папка', 'folder.created': 'Папка создана', 'folder.deleted': 'Папка удалена', 'folder.createFailed': 'Не удалось создать папку',
    'cover.title': 'Выбрать обложку', 'cover.saved': 'Обложка сохранена', 'cover.none': 'Нет артов', 'cover.noneShort': 'Нет обложки',
    'export.preparing': 'Собираю архив с картинками...', 'export.started': 'Экспорт начат', 'export.art': 'Экспорт арта',
    'export.failed': 'Ошибка экспорта: {message}', 'export.fileFailed': 'Не удалось получить файл',
    'import.invalidFile': 'Неверный файл', 'import.invalidFormat': 'Неверный формат', 'import.fieldMissing': 'Поле импорта не найдено',
    'import.noCharacter': 'Без персонажа', 'import.matchCharacter': 'Подбор под персонажа — можно уточнить галочками',
    'import.matchGame': 'Подбор под игру — можно уточнить галочками', 'import.chooseVolume': '{arts} · {games} · выберите объём',
    'import.allMode': 'Всё', 'import.pickMode': 'Выборочно', 'import.noData': 'Нет данных для выбора',
    'import.noMatches': 'В файле нет совпадений — выберите вручную', 'import.preselected': 'Предвыбрано {arts}',
    'import.noneSelected': 'Ничего не выбрано', 'import.otherProfile.title': 'Другой профиль',
    'import.otherProfile.message': 'Файл экспорта: {source}\nТекущий профиль: {current}\n\nИмпорт смешает данные разных пространств. Продолжить?',
    'import.otherProfile.ok': 'Всё равно импортировать', 'import.adding': '{arts} будут добавлены.',
    'context.open': 'Открыть', 'context.rename': 'Переименовать', 'context.favorite': 'В избранное', 'context.unfavorite': 'Убрать из избранного',
    'context.enableSelection': 'Включить выбор', 'context.disableSelection': 'Выключить режим', 'context.copyLink': 'Копировать ссылку',
    'context.importJson': 'Импорт JSON', 'context.addCharacter': 'Добавить персонажа', 'context.addArt': 'Добавить арт',
    'context.showArts': 'Показать арты', 'context.removeFilter': 'Снять фильтр', 'context.galleryFilter': 'Фильтр в галерее',
    'context.change': 'Изменить', 'context.deleteTag': 'Удалить тег ({count})', 'context.addTag': 'Добавить тег',
    'context.tagsForAllArts': 'Теги на все арты', 'context.deleteGame': 'Удалить игру', 'context.cover': 'Обложка',
    'context.addArts': 'Добавить арты', 'context.deleteCharacter': 'Удалить персонажа', 'context.deleteFolder': 'Удалить папку',
    'confirm.deleteGame.title': 'Удалить игру?', 'confirm.deleteGame.message': 'Игра «{id}» и её персонажи ({characters}) будут удалены. Связанные {arts} переместятся в корзину.',
    'confirm.deleteGame.emptyMessage': 'Игра «{id}» будет удалена.', 'confirm.profile.title': 'Другой профиль',
    'toast.saveNameFailed': 'Не удалось сохранить название', 'toast.addedArts': 'Добавлено {arts}', 'toast.tagsUpdated': 'Теги обновлены у {arts}',
    'toast.profileImportFailed': 'Ошибка импорта: {message}', 'toast.noImportMatches': 'В файле нет совпадений — выберите вручную',
    'delete.all': 'Удалить все', 'hint.doubleClickEdit': 'Двойной клик — редактировать', 'game.allArts': 'Все арты игры · {count}',
    'count.filtered': '{shown} из {total}', 'count.tag': '{count} тег', 'count.failed': ' · ошибок: {count}',
    'common.characters': 'Персонажи', 'common.arts': 'Арты', 'common.renamed': 'Переименовано',
    'forms.code': 'Код', 'forms.fullName': 'Полное название', 'forms.placeholderName': 'Имя',
    'toast.enterName': 'Введите имя', 'toast.selectGame': 'Выберите игру', 'toast.noCharacterArts': 'Нет артов у персонажа',
    'toast.noFolderArts': 'Нет артов в папке', 'toast.noGameArts': 'Нет артов у игры',
    'folder.placeholder': 'Референсы', 'tag.hiddenParen': ' (скрыт)', 'import.failed': ' / ошибок {count}',
    'context.characters': 'Персонажи', 'context.arts': 'Арты'
  ,
    'plural.art.one': '{count} арт', 'plural.art.few': '{count} арта', 'plural.art.many': '{count} артов', 'plural.art.other': '{count} артов',
    'plural.artLabel.one': 'арт', 'plural.artLabel.few': 'арта', 'plural.artLabel.many': 'артов', 'plural.artLabel.other': 'артов',
    'plural.character.one': '{count} персонаж', 'plural.character.few': '{count} персонажа', 'plural.character.many': '{count} персонажей', 'plural.character.other': '{count} персонажей',
    'plural.characterLabel.one': 'персонаж', 'plural.characterLabel.few': 'персонажа', 'plural.characterLabel.many': 'персонажей', 'plural.characterLabel.other': 'персонажей',
    'plural.game.one': '{count} игра', 'plural.game.few': '{count} игры', 'plural.game.many': '{count} игр', 'plural.game.other': '{count} игр',
    'plural.gameLabel.one': 'игра', 'plural.gameLabel.few': 'игры', 'plural.gameLabel.many': 'игр', 'plural.gameLabel.other': 'игр',
    'plural.tag.one': '{count} тег', 'plural.tag.few': '{count} тега', 'plural.tag.many': '{count} тегов', 'plural.tag.other': '{count} тегов',
    'plural.file.one': '{count} файл', 'plural.file.few': '{count} файла', 'plural.file.many': '{count} файлов', 'plural.file.other': '{count} файлов',
    'plural.item.one': '{count} элемент', 'plural.item.few': '{count} элемента', 'plural.item.many': '{count} элементов', 'plural.item.other': '{count} элементов',
    'plural.result.one': '{count} результат', 'plural.result.few': '{count} результата', 'plural.result.many': '{count} результатов', 'plural.result.other': '{count} результатов',
    'plural.favorite.one': '{count} избранный арт', 'plural.favorite.few': '{count} избранных арта', 'plural.favorite.many': '{count} избранных артов', 'plural.favorite.other': '{count} избранных артов',
    'toast.selectedArts': 'Выбрано: {arts}', 'toast.importedFiles': 'Импортировано {files}', 'toast.deletedItems': 'Удалено {items}', 'toast.foundResults': 'Найдено {results}'
  };
  var en = {
    'nav.all': 'All art', 'count.chars': '{count} chars', 'common.unknown': '—', 'forms.noCharacter': '— no character —', 'forms.tagPlaceholder': 'tag...', 'folder.unnamed': 'Unnamed folder', 'nav.games': 'Games', 'nav.folders': 'Folders', 'nav.tags': 'Tags', 'nav.favs': 'Favorites', 'nav.back': 'Back',
    'search.placeholder': 'Search...', 'search.arts': 'Search art…', 'search.character': 'Search characters…',
    'hide.show': 'Show hidden art', 'hide.hide': 'Hidden art is visible — click to hide it',
    'spoiler.toggle.off': 'Reveal spoilers', 'spoiler.toggle.on': 'Spoilers revealed — click to hide',
    'spoiler.reveal': 'Reveal spoiler',
    'hidden.toggle.off': 'Show hidden artworks', 'hidden.toggle.on': 'Hide hidden artworks',
    'drop.allArts': 'Drop to add to All artworks',
    'toast.importSummary': 'Imported: {imported} · skipped: {skipped} · errors: {errors}',
    'settings.tooltip': 'Settings', 'add.button': '+ Add',
    'boot.loading': 'Loading', 'boot.connecting': 'Connecting to server...', 'boot.failed.title': 'Startup failed', 'boot.failed.detail': 'Stage: {stage}. {detail}',
    'system.spoiler': 'Spoiler',
    'window.min': 'Minimize', 'window.max': 'Maximize', 'window.restore': 'Restore window', 'window.close': 'Close',
    'common.save': 'Save', 'common.cancel': 'Cancel', 'common.delete': 'Delete', 'common.error': 'Error', 'common.ok': 'OK', 'common.retry': 'Retry',
    'common.empty': 'Empty', 'common.add': 'Add', 'common.edit': 'Edit', 'common.rename': 'Rename',
    'common.close': 'Close', 'common.open': 'Open', 'common.copy': 'Copy', 'common.move': 'Move',
    'common.import': 'Import', 'common.export': 'Export', 'common.loading': 'Loading…', 'common.none': 'Nothing found',
    'forms.name': 'Name', 'forms.game': 'Game', 'forms.character': 'Character', 'forms.folder': 'Folder',
    'forms.tags': 'Tags', 'forms.action': 'Action', 'forms.target': 'Target section', 'forms.title': 'Title',
    'forms.url': 'Link', 'forms.color': 'Color', 'forms.palette': 'Palette', 'forms.newTag': 'New tag',
    'forms.existingTags': 'Existing tags', 'forms.newTags': 'New tags (comma separated)',
    'copy.move.title': 'Move art', 'copy.move': 'Move art?', 'copy.copy': 'Copy art?',
    'copy.move.done': 'Moved: {count}', 'copy.copy.done': 'Copied: {count}', 'copy.failed': 'Transfer error: {message}',
    'toast.saved': 'Saved', 'toast.deleted': 'Deleted', 'toast.cancelled': 'Cancelled', 'toast.linkCopied': 'Link copied',
    'toast.artCopied': 'Image copied',
    'update.available': 'ArtVault {version} is available. See Settings → About.',
    'toast.artCopyFailed': 'Could not copy the image',
    'context.copyArt': 'Copy image',
    'toast.importReady': 'Importing .artvault…', 'toast.exportReady': 'Exporting .artvault…', 'toast.selectArts': 'Select art',
    'toast.noArts': 'No art', 'toast.imported': 'Imported {count}', 'toast.error': 'Error: {message}',
    'toast.added': 'Added {count}', 'toast.updated': 'Updated', 'toast.tagCreated': 'Tag “{tag}” created',
    'toast.tagDeleted': 'Tag “{tag}” deleted', 'toast.packageError': 'Package error',
    'import.title': 'Import', 'import.selectFile': 'Select a file', 'import.all': 'Import all',
    'import.selected': 'Import selected', 'import.scope': 'Import scope',
    'export.title': 'Export', 'export.ready': 'Export ready · {size}',
    'trash.title': 'Trash', 'trash.empty': 'Trash is empty', 'trash.emptyHint': 'Deleted art from this profile will appear here.',
    'trash.restore': 'Restore', 'trash.restored': 'Art restored', 'trash.purge': 'Delete permanently',
    'trash.pending': 'Deletion incomplete', 'trash.retry': 'Retry deletion',
    'trash.fileLocked': 'Could not delete the file. Close any programs that have it open and retry.',
    'trash.purgeTitle': 'Delete art permanently?', 'trash.purgeMessage': 'The file will be deleted from disk and can no longer be restored from Trash.',
    'trash.previous': 'Previous', 'trash.next': 'Next', 'trash.moved': 'Art moved to Trash', 'trash.movedCount': 'Moved to Trash: {items}',
    'art.clipboardName': 'Clipboard image',
    'confirm.deleteArt.title': 'Delete art?', 'confirm.deleteArt.message': 'The art will move to this profile’s Trash.',
    'confirm.deleteAll.title': 'Move all art to Trash?', 'confirm.deleteAll.message': 'All {arts} will move to this profile’s Trash.',
    'confirm.deleteAll.confirmTitle': 'Confirm move to Trash',
    'confirm.deleteAll.confirmMessage': 'All {arts} in this profile will move to Trash.<br><br>Type <b>{phrase}</b> to continue.',
    'confirm.deleteAll.phrase': 'DELETE',
    'confirm.deleteAll.phraseHint': 'Type “{phrase}”',
    'confirm.deleteSelected.title': 'Delete selected art?',
    'confirm.deleteSelected.message': 'The selected {arts} will move to Trash.',
    'confirm.deleteCharacter.title': 'Delete character?',
    'confirm.deleteCharacter.message': 'The character and all of its art will be deleted.',
    'confirm.deleteCharacter.messageArts': 'The character “{name}” will be deleted and its {arts} will move to Trash.',
    'confirm.deleteGame.title': 'Delete game?', 'confirm.deleteFolder.title': 'Delete folder?', 'confirm.deleteFolder.message': 'Art will remain, but will be unlinked from this folder.',
    'confirm.deleteTag.title': 'Delete tag?', 'confirm.deleteTag.message': 'The tag “{tag}” will be removed from all art.',
    'confirm.import.title': 'Import?', 'confirm.import.ok': 'Import',
    'boot.openServer.title': 'Open through the server', 'boot.openServer.message': 'Do not open this file directly.<br>Run <b style="color:var(--accent)">start.bat</b> in the ArtVault folder — the browser will open automatically.<br><br>Or open: <code style="color:var(--accent)">http://localhost:3847</code>',
    'boot.serverOffline.title': 'Server is not running', 'boot.serverOffline.message': 'Run <b style="color:var(--accent)">start.bat</b> and wait a few seconds.<br><br>Address: <code style="color:var(--accent)">http://localhost:3847</code>',
    'boot.loadError.title': 'Loading error', 'boot.loadError.detail': 'Check the console (F12) and restart start.bat.',
    'profile.switchFailed': 'Could not switch profile', 'profile.switchTimeout': 'Profile switch timed out',
    'common.selected': 'Selected: {count}', 'common.select': 'Select', 'common.selection': 'Selection ✓', 'common.clearSelection': 'Clear selection',
    'common.all': 'All', 'common.continue': 'Continue', 'common.apply': 'Apply', 'common.create': 'Create', 'common.reset': 'Reset',
    'common.editData': 'Edit details', 'common.noName': 'No name', 'common.preview': 'preview', 'common.noGame': '— no game —',
    'common.noCharacter': '— no character —', 'common.createNew': '✦ Create...', 'common.art': 'Art #{id}',
    'nav.home': 'Home', 'nav.collection': 'Collection', 'nav.recent': 'Recent', 'nav.gallery': 'Gallery',
    'count.arts': '{count} artwork', 'count.characters': '{count} character', 'count.games': '{count} game',
    'bulk.migrate': 'To another section', 'bulk.tags': 'Tags', 'bulk.delete': 'Delete', 'bulk.noArtsSelected': 'Select art', 'bulk.noTarget': 'No section available for transfer',
    'bulk.targetMissing': 'No target section selected', 'bulk.title': 'Move art', 'bulk.from': 'from {profile}',
    'bulk.moveHint': 'Delete source art after the copy succeeds', 'bulk.copyHint': 'Keep art in the current section',
    'bulk.moveSourceDelete': ' Source files will be deleted only after a successful transfer.', 'bulk.failed': 'failed: {count}',
    'bulk.deletePartial': 'Deleted: {ok}, failed: {fail}',
    'bulk.dup.singleTitle': 'Art already exists in the target section',
    'bulk.dup.singleMessage': '“{title}” already exists in {profile}. What should we do?',
    'bulk.dup.bulkTitle': 'Matches in the target section',
    'bulk.dup.bulkMessage': '{count} of the selected items already exist in {profile}. Choose what to do with matches:',
    'bulk.dup.policy': 'For matching art',
    'bulk.dup.replace': 'Transfer with replace',
    'bulk.dup.replaceHint': 'Update the existing art in the target section',
    'bulk.dup.copyAnyway': 'Copy again',
    'bulk.dup.copyHint': 'Create a second copy in the target section',
    'bulk.dup.leave': 'Leave in place',
    'bulk.dup.leaveHint': 'Do not transfer matching art',
    'bulk.dup.delete': 'Delete these arts',
    'bulk.dup.deleteHint': 'Delete from {profile} (the section you are transferring from). Target section is unchanged',
    'bulk.dup.view': 'View matching arts',
    'bulk.dup.viewEmpty': 'Could not open preview',
    'bulk.dup.replaced': 'replaced: {count}',
    'bulk.dup.skipped': 'skipped: {count}',
    'bulk.dup.deleted': 'deleted from source: {count}',
    'bulk.tagsForArts': 'Tags for {arts}', 'bulk.selectedTags': 'Existing tags', 'bulk.newTags': 'New tags (comma separated)',
    'bulk.tagInstruction': '☑ — add, ☐ — remove from selected', 'bulk.noTags': 'No tags — enter new ones below',
    'sort.label': 'Sort:', 'sort.date': 'By date', 'sort.game': 'By game', 'sort.character': 'By character',
    'sort.characters': 'Characters:', 'sort.alphabetical': 'Alphabetical', 'sort.manual': 'Custom order',
    'empty.firstArt': 'Add your first art', 'empty.noOne': 'No one found', 'empty.tryAnother': 'Try another name or clear the search',
    'empty.noArts': 'No art', 'empty.dropFiles': 'Click, right-click, or drag files here', 'empty.dropFilesHere': 'Click, right-click, or drag files into this area',
    'empty.addToFolder': 'Add art to this folder using ✎ on an art item', 'empty.favorite': 'Click ❤ on an art item', 'empty.noArtsWithTag': 'No art with this tag',
    'empty.noTags': 'No tags', 'empty.createTag': 'Right-click an empty area to create a tag, or use “Manage tags”',
    'tag.hidden': 'hidden', 'tag.hiding': 'hiding', 'tag.manage': 'Manage tags', 'tag.new': 'New tag',
    'tag.edit': 'Edit tag', 'tag.namePlaceholder': 'tag name', 'tag.customColor': 'Custom color',
    'tag.hidingTitle': 'Hiding tag', 'tag.hidingHint': 'Art with this tag is hidden until the eye toggle in the header is enabled',
    'tag.resetColor': 'Reset color', 'tag.colorReset': 'Color reset', 'tag.enterName': 'Enter a name',
    'tag.systemRename': 'A system tag cannot be renamed', 'tag.exists': 'This tag already exists', 'tag.created': 'Tag “{tag}” created',
    'tag.updated': 'Tag updated', 'tag.noneYet': 'No tags yet — create one above', 'tag.hiddenShort': ' · hiding',
    'tag.createHint': 'Hidden until the eye toggle in the header is enabled', 'tag.noneInCollection': 'No tags in the collection',
    'art.add': 'Add art', 'art.edit': 'Edit', 'art.rename': 'Rename art', 'art.renamed': 'Art renamed',
    'art.title': 'Art title', 'art.titlePlaceholder': 'Title of this art', 'art.noFile': 'Select images or folders',
    'art.url': 'Load from URL', 'art.loadingUrl': 'Loading...', 'art.notImage': 'Not an image', 'art.ready': '✓ Ready',
    'art.dropFolders': 'Drag folders or <u style="cursor:pointer">click to choose</u>', 'art.folderCharacter': 'folder = character · Chrome/Edge',
    'art.dropFiles': 'Drag files or click', 'art.tagPlaceholder': 'tag...', 'art.selectExistingTags': 'Choose existing tags · create new ones in “Tags”',
    'game.new': 'New game', 'game.edit': 'Edit game', 'game.code': 'Code', 'game.fullName': 'Full name',
    'game.fieldsRequired': 'Fill in all fields', 'game.codeExists': 'This code already exists', 'game.added': 'Game added', 'game.deleted': 'Game deleted',
    'character.new': 'New character', 'character.added': 'Character added', 'character.created': 'Character created',
    'folder.new': 'New folder', 'folder.created': 'Folder created', 'folder.deleted': 'Folder deleted', 'folder.createFailed': 'Could not create folder',
    'cover.title': 'Choose cover', 'cover.saved': 'Cover saved', 'cover.none': 'No art', 'cover.noneShort': 'No cover',
    'export.preparing': 'Preparing image archive...', 'export.started': 'Export started', 'export.art': 'Export art',
    'export.failed': 'Export error: {message}', 'export.fileFailed': 'Could not get file',
    'import.invalidFile': 'Invalid file', 'import.invalidFormat': 'Invalid format', 'import.fieldMissing': 'Import field not found',
    'import.noCharacter': 'No character', 'import.matchCharacter': 'Matched for character — refine using checkboxes',
    'import.matchGame': 'Matched for game — refine using checkboxes', 'import.chooseVolume': '{arts} · {games} · choose scope',
    'import.allMode': 'All', 'import.pickMode': 'Select', 'import.noData': 'No data to select',
    'import.noMatches': 'No matches in the file — select manually', 'import.preselected': 'Preselected {arts}',
    'import.noneSelected': 'Nothing selected', 'import.otherProfile.title': 'Different profile',
    'import.otherProfile.message': 'Export file: {source}\nCurrent profile: {current}\n\nImporting will mix data from different spaces. Continue?',
    'import.otherProfile.ok': 'Import anyway', 'import.adding': '{arts} will be added.',
    'context.open': 'Open', 'context.rename': 'Rename', 'context.favorite': 'Add to favorites', 'context.unfavorite': 'Remove from favorites',
    'context.enableSelection': 'Enable selection', 'context.disableSelection': 'Disable selection', 'context.copyLink': 'Copy link',
    'context.importJson': 'Import JSON', 'context.addCharacter': 'Add character', 'context.addArt': 'Add art',
    'context.showArts': 'Show art', 'context.removeFilter': 'Clear filter', 'context.galleryFilter': 'Filter in gallery',
    'context.change': 'Edit', 'context.deleteTag': 'Delete tag ({count})', 'context.addTag': 'Add tag',
    'context.tagsForAllArts': 'Tags for all art', 'context.deleteGame': 'Delete game', 'context.cover': 'Cover',
    'context.addArts': 'Add art', 'context.deleteCharacter': 'Delete character', 'context.deleteFolder': 'Delete folder',
    'confirm.deleteGame.title': 'Delete game?', 'confirm.deleteGame.message': 'The game “{id}” and its associated {characters} will be deleted. Its {arts} will move to Trash.',
    'confirm.deleteGame.emptyMessage': 'Game “{id}” will be deleted.', 'confirm.profile.title': 'Different profile',
    'toast.saveNameFailed': 'Could not save name', 'toast.addedArts': 'Added {arts}', 'toast.tagsUpdated': 'Updated tags on {arts}',
    'toast.profileImportFailed': 'Import error: {message}', 'toast.noImportMatches': 'No matches in the file — select manually',
    'delete.all': 'Delete all', 'hint.doubleClickEdit': 'Double-click to edit', 'game.allArts': 'All game art · {count}',
    'count.filtered': '{shown} of {total}', 'count.tag': '{count} tag', 'count.failed': ' · failed: {count}',
    'common.characters': 'Characters', 'common.arts': 'Art', 'common.renamed': 'Renamed',
    'forms.code': 'Code', 'forms.fullName': 'Full name', 'forms.placeholderName': 'Name',
    'toast.enterName': 'Enter a name', 'toast.selectGame': 'Select a game', 'toast.noCharacterArts': 'No art for this character',
    'toast.noFolderArts': 'No art in this folder', 'toast.noGameArts': 'No art for this game',
    'folder.placeholder': 'References', 'tag.hiddenParen': ' (hidden)', 'import.failed': ' / failed {count}',
    'context.characters': 'Characters', 'context.arts': 'Art'
  ,
    'plural.art.one': '{count} artwork', 'plural.art.few': '{count} artworks', 'plural.art.many': '{count} artworks', 'plural.art.other': '{count} artworks',
    'plural.artLabel.one': 'artwork', 'plural.artLabel.few': 'artworks', 'plural.artLabel.many': 'artworks', 'plural.artLabel.other': 'artworks',
    'plural.character.one': '{count} character', 'plural.character.few': '{count} characters', 'plural.character.many': '{count} characters', 'plural.character.other': '{count} characters',
    'plural.characterLabel.one': 'character', 'plural.characterLabel.few': 'characters', 'plural.characterLabel.many': 'characters', 'plural.characterLabel.other': 'characters',
    'plural.game.one': '{count} game', 'plural.game.few': '{count} games', 'plural.game.many': '{count} games', 'plural.game.other': '{count} games',
    'plural.gameLabel.one': 'game', 'plural.gameLabel.few': 'games', 'plural.gameLabel.many': 'games', 'plural.gameLabel.other': 'games',
    'plural.tag.one': '{count} tag', 'plural.tag.few': '{count} tags', 'plural.tag.many': '{count} tags', 'plural.tag.other': '{count} tags',
    'plural.file.one': '{count} file', 'plural.file.few': '{count} files', 'plural.file.many': '{count} files', 'plural.file.other': '{count} files',
    'plural.item.one': '{count} item', 'plural.item.few': '{count} items', 'plural.item.many': '{count} items', 'plural.item.other': '{count} items',
    'plural.result.one': '{count} result', 'plural.result.few': '{count} results', 'plural.result.many': '{count} results', 'plural.result.other': '{count} results',
    'plural.favorite.one': '{count} favorite', 'plural.favorite.few': '{count} favorites', 'plural.favorite.many': '{count} favorites', 'plural.favorite.other': '{count} favorites',
    'toast.selectedArts': 'Selected: {arts}', 'toast.importedFiles': 'Imported {files}', 'toast.deletedItems': 'Deleted {items}', 'toast.foundResults': 'Found {results}'
  };
  var dictionaries = { ru: ru, en: en };
  var language = (document.documentElement.lang || 'ru').toLowerCase() === 'en' ? 'en' : 'ru';

  function pluralCategory(count) {
    var n = Math.abs(Math.trunc(Number(count)));
    if (!isFinite(n)) n = 0;
    try {
      return new Intl.PluralRules(language === 'en' ? 'en' : 'ru').select(n);
    } catch (_) {
      if (language === 'en') return n === 1 ? 'one' : 'other';
      var mod10 = n % 10, mod100 = n % 100;
      if (mod10 === 1 && mod100 !== 11) return 'one';
      if (mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14)) return 'few';
      return 'many';
    }
  }
  function fill(template, params) {
    return String(template).replace(/\{(\w+)\}/g, function (_, name) {
      return params && params[name] != null ? params[name] : '{' + name + '}';
    });
  }
  function tp(kind, count, params) {
    var n = Math.trunc(Number(count));
    if (!isFinite(n)) n = 0;
    var cat = pluralCategory(n);
    var key = 'plural.' + kind + '.' + cat;
    var fallback = 'plural.' + kind + '.other';
    var value = (dictionaries[language] && (dictionaries[language][key] || dictionaries[language][fallback])) || ru[key] || ru[fallback] || kind;
    var merged = { count: n };
    if (params) for (var k in params) if (Object.prototype.hasOwnProperty.call(params, k)) merged[k] = params[k];
    return fill(value, merged);
  }
  function tpl(kind, count) {
    return tp(kind + 'Label', count);
  }
  function t(key, params) {
    try {
      if (params && params.count != null) {
        if (key === 'count.arts') return tp('art', params.count);
        if (key === 'count.characters' || key === 'count.chars') return tp('character', params.count);
        if (key === 'count.games') return tp('game', params.count);
        if (key === 'count.tag') return tp('tag', params.count);
      }
      var value = (dictionaries[language] && dictionaries[language][key]) || ru[key] || key;
      return fill(value, params);
    } catch (_) { return String(key || ''); }
  }

  function applyDom(root) {
    try {
      root = root || document;
      function all(attr) { return root.querySelectorAll ? root.querySelectorAll('[' + attr + ']') : []; }
      Array.prototype.forEach.call(all('data-i18n'), function (el) { el.textContent = t(el.getAttribute('data-i18n')); });
      Array.prototype.forEach.call(all('data-i18n-placeholder'), function (el) { el.placeholder = t(el.getAttribute('data-i18n-placeholder')); });
      Array.prototype.forEach.call(all('data-i18n-title'), function (el) { el.title = t(el.getAttribute('data-i18n-title')); });
      Array.prototype.forEach.call(all('data-i18n-aria'), function (el) { el.setAttribute('aria-label', t(el.getAttribute('data-i18n-aria'))); });
    } catch (_) { /* i18n must not interrupt application startup */ }
  }
  function setLanguage(lang) {
    try {
      language = lang === 'en' ? 'en' : 'ru';
      document.documentElement.lang = language;
      applyDom();
      global.dispatchEvent(new CustomEvent('artvault:languagechanged', { detail: { language: language } }));
    } catch (_) { /* ignore */ }
    return language;
  }
  function dictionariesMatch() {
    var rk = Object.keys(ru).sort(), ek = Object.keys(en).sort();
    return rk.length === ek.length && rk.every(function (key, index) { return key === ek[index]; });
  }
  global.ArtVaultI18n = {
    t: t, tp: tp, tpl: tpl, pluralCategory: pluralCategory, setLanguage: setLanguage, getLanguage: function () { return language; }, applyDom: applyDom,
    setReducedMotion: function (enabled) { document.body.classList.toggle('reduced-motion', !!enabled); },
    dictionariesMatch: dictionariesMatch
  };
  global.t = function () { return t.apply(null, arguments); };
  global.tp = function () { return tp.apply(null, arguments); };
  global.tpl = function () { return tpl.apply(null, arguments); };
  document.addEventListener('DOMContentLoaded', function () { applyDom(); });
})(window);
